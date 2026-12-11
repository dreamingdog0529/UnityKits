using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace UnityKits.Input
{
    public sealed class InputHints
    {
        private const int InitialRevision = 1;
        private const string Composite2DVector = "2DVector";
        private const string CompositeDpad = "Dpad";
        private const string Composite1DAxis = "1DAxis";
        private const string CompositeOneModifier = "OneModifier";
        private const string CompositeTwoModifiers = "TwoModifiers";
        private const char CompositeParameterPrefix = '(';

        private const int ExactFamilyAndSchemeScore = 4;
        private const int BaseFamilyAndSchemeScore = 3;
        private const int SchemeOnlyScore = 2;
        private const int UngroupedFamilyMatchScore = 1;

        private readonly InputService _service;
        private readonly InputActionAsset _asset;
        private readonly InputDevices _devices;
        private readonly InputBindings _bindings;
        private readonly IInputHintFormatter _formatter;
        private readonly Dictionary<InputAction, CacheEntry> _cache = new();
        private readonly Action _onBindingsChanged;
        private readonly Action _onActiveDeviceChanged;

        private InputDeviceFamily? _forcedDeviceFamily;
        private InputDeviceFamily _lastEffectiveDeviceFamily;
        private string? _lastActiveControlScheme;
        private int _revision = InitialRevision;
        private bool _disposed;

        internal InputHints(InputService service, InputActionAsset asset, IInputHintFormatter? formatter)
        {
            _service = service;
            _asset = asset;
            _devices = service.Devices;
            _bindings = service.Bindings;
            _formatter = formatter ?? DefaultInputHintFormatter.Default;

            _lastEffectiveDeviceFamily = EffectiveDeviceFamily;
            _lastActiveControlScheme = _devices.ActiveControlScheme;

            _onBindingsChanged = OnBindingsChanged;
            _onActiveDeviceChanged = OnActiveDeviceChanged;

            _bindings.Changed += _onBindingsChanged;
            _devices.ActiveDeviceChanged += _onActiveDeviceChanged;
        }

        internal InputService Service => _service;

        public InputDeviceFamily? ForcedDeviceFamily
        {
            get => _forcedDeviceFamily;
            set
            {
                _service.ThrowIfDisposed();
                if (_forcedDeviceFamily == value)
                    return;

                _forcedDeviceFamily = value;
                _lastEffectiveDeviceFamily = EffectiveDeviceFamily;
                _lastActiveControlScheme = _devices.ActiveControlScheme;
                InvalidateAndNotify();
            }
        }

        public InputDeviceFamily EffectiveDeviceFamily => _forcedDeviceFamily ?? _devices.ActiveDeviceFamily;

        public event Action? Changed;

        public InputHint GetHint(InputButton button)
        {
            _service.ThrowIfDisposed();
            if (!button.IsValid)
                return InputHint.Unbound;

            return GetHint(button.Action!);
        }

        public InputHint GetHint<T>(InputValue<T> value)
            where T : struct
        {
            _service.ThrowIfDisposed();
            if (!value.IsValid)
                return InputHint.Unbound;

            return GetHint(value.Action!);
        }

        public InputHint GetHint(InputAction action)
        {
            _service.ThrowIfDisposed();
            _service.ValidateActionBelongsToAsset(action);

            if (_cache.TryGetValue(action, out var entry) && entry.Revision == _revision)
                return entry.Hint;

            var hint = ResolveHintForCurrentContext(action);
            _cache[action] = new CacheEntry(_revision, hint);
            return hint;
        }

        public InputHint GetHint(string mapName, string actionName)
        {
            _service.ThrowIfDisposed();
            var action = _service.ResolveActionInternal(mapName, actionName);
            return GetHint(action);
        }

        public InputHint GetHintForSlot(InputAction action, int bindingIndex, InputDeviceFamily? deviceFamily = null)
        {
            _service.ThrowIfDisposed();
            _service.ValidateActionBelongsToAsset(action);

            var bindings = action.bindings;
            if (bindingIndex < 0 || bindingIndex >= bindings.Count)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(bindingIndex),
                    bindingIndex,
                    "バインディングの範囲外です。"
                );
            }

            var binding = bindings[bindingIndex];
            if (binding.isComposite)
                return BuildCompositeHint(
                    action,
                    bindingIndex,
                    targetGroup: null,
                    schemeNameOverride: null,
                    deviceFamily
                );

            return BuildSingleHint(action, bindingIndex, schemeNameOverride: null, deviceFamily);
        }

        public InputHint GetHintForScheme(
            InputAction action,
            string controlScheme,
            InputDeviceFamily? deviceFamily = null
        )
        {
            _service.ThrowIfDisposed();
            _service.ValidateActionBelongsToAsset(action);

            if (controlScheme is null)
                throw new ArgumentNullException(nameof(controlScheme));
            if (string.IsNullOrWhiteSpace(controlScheme))
                throw new ArgumentException("コントロールスキーム名が空または空白のみです。", nameof(controlScheme));

            return ResolveHintForSchemeCore(
                action,
                controlScheme.Trim(),
                deviceFamily,
                includeUngroupedFallback: false
            );
        }

        internal void DisposeInternal()
        {
            if (_disposed)
                return;

            _disposed = true;
            _bindings.Changed -= _onBindingsChanged;
            _devices.ActiveDeviceChanged -= _onActiveDeviceChanged;
            _cache.Clear();
            Changed = null;
        }

        private void OnBindingsChanged()
        {
            if (_disposed)
                return;

            InvalidateAndNotify();
        }

        private void OnActiveDeviceChanged()
        {
            if (_disposed)
                return;

            var nextScheme = _devices.ActiveControlScheme;
            if (_forcedDeviceFamily.HasValue)
            {
                _lastActiveControlScheme = nextScheme;
                return;
            }

            var nextFamily = EffectiveDeviceFamily;
            if (
                nextFamily == _lastEffectiveDeviceFamily
                && string.Equals(nextScheme, _lastActiveControlScheme, StringComparison.Ordinal)
            )
            {
                return;
            }

            _lastEffectiveDeviceFamily = nextFamily;
            _lastActiveControlScheme = nextScheme;
            InvalidateAndNotify();
        }

        private void InvalidateAndNotify()
        {
            unchecked
            {
                _revision++;
                if (_revision == 0)
                    _revision = InitialRevision;
            }

            _cache.Clear();
            Changed?.Invoke();
        }

        private InputHint ResolveHintForCurrentContext(InputAction action)
        {
            var forcedFamily = _forcedDeviceFamily;
            if (forcedFamily.HasValue)
            {
                return forcedFamily.Value == InputDeviceFamily.Unknown
                    ? ResolveFirstValidHint(action)
                    : ResolveHintForFamily(action, forcedFamily.Value);
            }

            var effectiveFamily = EffectiveDeviceFamily;
            var activeScheme = _devices.ActiveControlScheme;
            if (!string.IsNullOrEmpty(activeScheme))
            {
                return ResolveHintForSchemeCore(
                    action,
                    activeScheme!,
                    effectiveFamily != InputDeviceFamily.Unknown ? effectiveFamily : null,
                    includeUngroupedFallback: effectiveFamily != InputDeviceFamily.Unknown
                );
            }

            if (effectiveFamily != InputDeviceFamily.Unknown)
                return ResolveHintForFamily(action, effectiveFamily);

            return ResolveFirstValidHint(action);
        }

        private InputHint ResolveHintForSchemeCore(
            InputAction action,
            string schemeNameOrGroup,
            InputDeviceFamily? preferredFamily,
            bool includeUngroupedFallback
        )
        {
            var scheme = FindControlScheme(schemeNameOrGroup);
            var targetGroup = scheme.HasValue ? scheme.Value.bindingGroup : schemeNameOrGroup;
            var resolvedSchemeName = scheme.HasValue ? scheme.Value.name : schemeNameOrGroup;

            var bestIndex = -1;
            var bestScore = 0;
            var bestIsComposite = false;
            var bindings = action.bindings;

            for (var i = 0; i < bindings.Count; i++)
            {
                var binding = bindings[i];
                if (binding.isPartOfComposite)
                    continue;

                if (binding.isComposite)
                {
                    var score = ScoreCompositeForScheme(bindings, i, targetGroup, preferredFamily);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestIndex = i;
                        bestIsComposite = true;
                    }

                    i = SkipCompositeParts(bindings, i);
                    continue;
                }

                if (string.IsNullOrEmpty(binding.effectivePath))
                    continue;

                if (!InputBindingPathRules.ContainsGroup(binding.groups.AsSpan(), targetGroup.AsSpan()))
                    continue;

                var singleScore = ScoreSingleForPreferredFamily(binding.effectivePath, preferredFamily);
                if (singleScore > bestScore)
                {
                    bestScore = singleScore;
                    bestIndex = i;
                    bestIsComposite = false;
                }
            }

            if (bestIndex >= 0)
            {
                return bestIsComposite
                    ? BuildCompositeHint(action, bestIndex, targetGroup, resolvedSchemeName, preferredFamily)
                    : BuildSingleHint(action, bestIndex, resolvedSchemeName, preferredFamily);
            }

            if (includeUngroupedFallback && preferredFamily.HasValue)
                return ResolveUngroupedHintForFamily(action, preferredFamily.Value);

            return InputHint.Unbound;
        }

        private InputHint ResolveUngroupedHintForFamily(InputAction action, InputDeviceFamily targetFamily)
        {
            var bindings = action.bindings;
            for (var i = 0; i < bindings.Count; i++)
            {
                var binding = bindings[i];
                if (binding.isPartOfComposite)
                    continue;

                if (binding.isComposite)
                {
                    if (!InputBindingPathRules.HasAnyGroup(binding.groups.AsSpan()))
                    {
                        var hasMatch = false;
                        var hasGroupedPart = false;
                        for (var j = i + 1; j < bindings.Count && bindings[j].isPartOfComposite; j++)
                        {
                            var part = bindings[j];
                            if (InputBindingPathRules.HasAnyGroup(part.groups.AsSpan()))
                            {
                                hasGroupedPart = true;
                                break;
                            }

                            if (string.IsNullOrEmpty(part.effectivePath))
                                continue;

                            var partLayout = DefaultInputHintFormatter.ExtractDeviceLayout(part.effectivePath);
                            if (DefaultInputHintFormatter.MatchLayoutToFamilyScore(partLayout, targetFamily) > 0)
                                hasMatch = true;
                        }

                        if (!hasGroupedPart && hasMatch)
                            return BuildCompositeHint(
                                action,
                                i,
                                targetGroup: null,
                                schemeNameOverride: string.Empty,
                                targetFamily
                            );
                    }

                    i = SkipCompositeParts(bindings, i);
                    continue;
                }

                if (string.IsNullOrEmpty(binding.effectivePath))
                    continue;

                if (InputBindingPathRules.HasAnyGroup(binding.groups.AsSpan()))
                    continue;

                var layout = DefaultInputHintFormatter.ExtractDeviceLayout(binding.effectivePath);
                if (DefaultInputHintFormatter.MatchLayoutToFamilyScore(layout, targetFamily) > 0)
                    return BuildSingleHint(action, i, schemeNameOverride: string.Empty, targetFamily);
            }

            return InputHint.Unbound;
        }

        private InputHint ResolveHintForFamily(InputAction action, InputDeviceFamily targetFamily)
        {
            var bestIndex = -1;
            var bestScore = 0;
            var bestIsComposite = false;
            string? bestGroup = null;
            string? bestSchemeName = null;

            var bindings = action.bindings;
            for (var i = 0; i < bindings.Count; i++)
            {
                var binding = bindings[i];
                if (binding.isPartOfComposite)
                    continue;

                if (binding.isComposite)
                {
                    var score = ScoreCompositeForFamily(
                        bindings,
                        i,
                        targetFamily,
                        out var matchedGroup,
                        out var matchedSchemeName
                    );
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestIndex = i;
                        bestIsComposite = true;
                        bestGroup = matchedGroup;
                        bestSchemeName = matchedSchemeName;
                    }

                    i = SkipCompositeParts(bindings, i);
                    continue;
                }

                if (string.IsNullOrEmpty(binding.effectivePath))
                    continue;

                var singleScore = ScoreSingleForFamily(binding, targetFamily, out var singleSchemeName);
                if (singleScore > bestScore)
                {
                    bestScore = singleScore;
                    bestIndex = i;
                    bestIsComposite = false;
                    bestGroup = null;
                    bestSchemeName = singleSchemeName;
                }
            }

            if (bestIndex < 0)
                return InputHint.Unbound;

            return bestIsComposite
                ? BuildCompositeHint(action, bestIndex, bestGroup, bestSchemeName, targetFamily)
                : BuildSingleHint(action, bestIndex, bestSchemeName, targetFamily);
        }

        private InputHint ResolveFirstValidHint(InputAction action)
        {
            var bindings = action.bindings;
            for (var i = 0; i < bindings.Count; i++)
            {
                var binding = bindings[i];
                if (binding.isPartOfComposite)
                    continue;

                if (binding.isComposite)
                {
                    var hint = BuildCompositeHint(
                        action,
                        i,
                        targetGroup: null,
                        schemeNameOverride: null,
                        explicitFamily: null
                    );
                    if (hint.IsBound)
                        return hint;

                    i = SkipCompositeParts(bindings, i);
                    continue;
                }

                if (!string.IsNullOrEmpty(binding.effectivePath))
                    return BuildSingleHint(action, i, schemeNameOverride: null, explicitFamily: null);
            }

            return InputHint.Unbound;
        }

        private InputHint BuildSingleHint(
            InputAction action,
            int bindingIndex,
            string? schemeNameOverride,
            InputDeviceFamily? explicitFamily
        )
        {
            var binding = action.bindings[bindingIndex];
            if (string.IsNullOrEmpty(binding.effectivePath))
                return InputHint.Unbound;

            var part = BuildPart(action, bindingIndex, explicitFamily);
            var schemeName = schemeNameOverride ?? ResolveSchemeNameFromGroups(binding.groups);
            return new InputHint(
                isBound: true,
                kind: InputHintKind.Single,
                deviceFamily: part.DeviceFamily,
                controlScheme: schemeName,
                displayText: part.DisplayText,
                parts: new[] { part }
            );
        }

        private InputHint BuildCompositeHint(
            InputAction action,
            int compositeIndex,
            string? targetGroup,
            string? schemeNameOverride,
            InputDeviceFamily? explicitFamily
        )
        {
            var bindings = action.bindings;
            var compositeBinding = bindings[compositeIndex];
            var parentMatchesGroup =
                !string.IsNullOrEmpty(targetGroup)
                && InputBindingPathRules.ContainsGroup(compositeBinding.groups.AsSpan(), targetGroup.AsSpan());

            List<InputHintPart>? parts = null;
            string? firstPartGroups = null;

            for (var i = compositeIndex + 1; i < bindings.Count && bindings[i].isPartOfComposite; i++)
            {
                var partBinding = bindings[i];
                if (string.IsNullOrEmpty(partBinding.effectivePath))
                    continue;

                if (
                    !string.IsNullOrEmpty(targetGroup)
                    && !parentMatchesGroup
                    && !InputBindingPathRules.ContainsGroup(partBinding.groups.AsSpan(), targetGroup.AsSpan())
                )
                {
                    continue;
                }

                parts ??= new List<InputHintPart>(4);
                parts.Add(BuildPart(action, i, explicitFamily));
                if (string.IsNullOrEmpty(firstPartGroups) && !string.IsNullOrEmpty(partBinding.groups))
                    firstPartGroups = partBinding.groups;
            }

            if (parts is null || parts.Count == 0)
                return InputHint.Unbound;

            var kind = ClassifyCompositeKind(compositeBinding.effectivePath);
            var displayText = _formatter.FormatCompositeDisplayText(kind, parts) ?? string.Empty;
            var resolvedFamily =
                explicitFamily.HasValue && explicitFamily.Value != InputDeviceFamily.Unknown
                    ? explicitFamily.Value
                    : parts[0].DeviceFamily;
            var schemeName = schemeNameOverride
                ?? ResolveSchemeNameFromGroups(
                    !string.IsNullOrEmpty(firstPartGroups) ? firstPartGroups : compositeBinding.groups
                );

            return new InputHint(
                isBound: true,
                kind: kind,
                deviceFamily: resolvedFamily,
                controlScheme: schemeName,
                displayText: displayText,
                parts: parts
            );
        }

        private InputHintPart BuildPart(InputAction action, int bindingIndex, InputDeviceFamily? explicitFamily)
        {
            var binding = action.bindings[bindingIndex];
            var effectivePath = binding.effectivePath ?? string.Empty;

            string? deviceLayoutName;
            string? controlPath;
            string rawDisplay;
            // ヘッドレスの batchmode 環境では実キーボードへの QueryKeyNameCommand IOCTL が X11 ディスプレイ欠如で
            // ネイティブ SIGSEGV を起こすことがあるため、実コントロールを参照しないパス単体解決へフォールバックする
            if (Application.isBatchMode && SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                rawDisplay = InputControlPath.ToHumanReadableString(
                    effectivePath,
                    out deviceLayoutName,
                    out controlPath,
                    InputControlPath.HumanReadableStringOptions.OmitDevice
                ) ?? string.Empty;
            }
            else
            {
                rawDisplay = action.GetBindingDisplayString(bindingIndex, out deviceLayoutName, out controlPath)
                    ?? string.Empty;
            }

            var resolvedLayout = !string.IsNullOrWhiteSpace(deviceLayoutName)
                ? deviceLayoutName
                : DefaultInputHintFormatter.ExtractDeviceLayout(effectivePath);

            var controlName = !string.IsNullOrWhiteSpace(controlPath)
                ? controlPath
                : DefaultInputHintFormatter.ExtractControlPathWithoutDevice(effectivePath);

            var partFamily = ResolvePartDeviceFamily(explicitFamily, resolvedLayout);
            var glyphKey = _formatter.FormatGlyphKey(partFamily, resolvedLayout, effectivePath, controlName)
                ?? string.Empty;
            var displayText = _formatter.FormatPartDisplayText(rawDisplay, partFamily, effectivePath, controlName)
                ?? string.Empty;
            var partName = binding.isPartOfComposite ? (binding.name ?? string.Empty) : string.Empty;

            return new InputHintPart(
                ControlPath: effectivePath,
                ControlName: controlName,
                DisplayText: displayText,
                GlyphKey: glyphKey,
                PartName: partName,
                DeviceFamily: partFamily,
                BindingIndex: bindingIndex
            );
        }

        private InputDeviceFamily ResolvePartDeviceFamily(InputDeviceFamily? explicitFamily, string? layout)
        {
            if (explicitFamily.HasValue && explicitFamily.Value != InputDeviceFamily.Unknown)
                return explicitFamily.Value;

            var currentEffective = EffectiveDeviceFamily;
            if (
                currentEffective != InputDeviceFamily.Unknown
                && DefaultInputHintFormatter.MatchLayoutToFamilyScore(layout, currentEffective) > 0
            )
            {
                return currentEffective;
            }

            return DefaultInputHintFormatter.ResolveDeviceFamilyFromLayout(layout);
        }

        private int ScoreSingleForPreferredFamily(string effectivePath, InputDeviceFamily? preferredFamily)
        {
            if (!preferredFamily.HasValue || preferredFamily.Value == InputDeviceFamily.Unknown)
                return SchemeOnlyScore;

            var layout = DefaultInputHintFormatter.ExtractDeviceLayout(effectivePath);
            var layoutScore = DefaultInputHintFormatter.MatchLayoutToFamilyScore(layout, preferredFamily.Value);
            return layoutScore switch
            {
                2 => ExactFamilyAndSchemeScore,
                1 => BaseFamilyAndSchemeScore,
                _ => SchemeOnlyScore,
            };
        }

        private int ScoreCompositeForScheme(
            UnityEngine.InputSystem.Utilities.ReadOnlyArray<InputBinding> bindings,
            int compositeIndex,
            string targetGroup,
            InputDeviceFamily? preferredFamily
        )
        {
            var parentMatchesGroup = InputBindingPathRules.ContainsGroup(
                bindings[compositeIndex].groups.AsSpan(),
                targetGroup.AsSpan()
            );
            var bestPartScore = 0;

            for (var i = compositeIndex + 1; i < bindings.Count && bindings[i].isPartOfComposite; i++)
            {
                var part = bindings[i];
                if (string.IsNullOrEmpty(part.effectivePath))
                    continue;

                if (
                    !parentMatchesGroup
                    && !InputBindingPathRules.ContainsGroup(part.groups.AsSpan(), targetGroup.AsSpan())
                )
                {
                    continue;
                }

                var score = ScoreSingleForPreferredFamily(part.effectivePath, preferredFamily);
                if (score > bestPartScore)
                    bestPartScore = score;
            }

            return bestPartScore;
        }

        private int ScoreSingleForFamily(InputBinding binding, InputDeviceFamily targetFamily, out string? schemeName)
        {
            var layout = DefaultInputHintFormatter.ExtractDeviceLayout(binding.effectivePath);
            var layoutScore = DefaultInputHintFormatter.MatchLayoutToFamilyScore(layout, targetFamily);
            var groups = binding.groups.AsSpan();

            if (!InputBindingPathRules.HasAnyGroup(groups))
            {
                schemeName = string.Empty;
                return layoutScore > 0 ? UngroupedFamilyMatchScore : 0;
            }

            if (TryFindMatchingSchemeForGroups(groups, targetFamily, out var matchedScheme))
            {
                schemeName = matchedScheme.name;
                return layoutScore switch
                {
                    2 => ExactFamilyAndSchemeScore,
                    1 => BaseFamilyAndSchemeScore,
                    _ => SchemeOnlyScore,
                };
            }

            schemeName = null;
            return 0;
        }

        private int ScoreCompositeForFamily(
            UnityEngine.InputSystem.Utilities.ReadOnlyArray<InputBinding> bindings,
            int compositeIndex,
            InputDeviceFamily targetFamily,
            out string? matchedGroup,
            out string? matchedSchemeName
        )
        {
            var compositeBinding = bindings[compositeIndex];
            var parentGroups = compositeBinding.groups.AsSpan();
            var parentHasGroups = InputBindingPathRules.HasAnyGroup(parentGroups);

            var bestScore = 0;
            matchedGroup = null;
            matchedSchemeName = null;

            for (var i = compositeIndex + 1; i < bindings.Count && bindings[i].isPartOfComposite; i++)
            {
                var part = bindings[i];
                if (string.IsNullOrEmpty(part.effectivePath))
                    continue;

                var effectiveGroups = InputBindingPathRules.HasAnyGroup(part.groups.AsSpan())
                    ? part.groups.AsSpan()
                    : parentGroups;
                var hasGroups = InputBindingPathRules.HasAnyGroup(effectiveGroups) || parentHasGroups;

                var layout = DefaultInputHintFormatter.ExtractDeviceLayout(part.effectivePath);
                var layoutScore = DefaultInputHintFormatter.MatchLayoutToFamilyScore(layout, targetFamily);

                if (!hasGroups)
                {
                    if (layoutScore > 0 && UngroupedFamilyMatchScore > bestScore)
                    {
                        bestScore = UngroupedFamilyMatchScore;
                        matchedGroup = null;
                        matchedSchemeName = string.Empty;
                    }

                    continue;
                }

                if (TryFindMatchingSchemeForGroups(effectiveGroups, targetFamily, out var scheme))
                {
                    var score = layoutScore switch
                    {
                        2 => ExactFamilyAndSchemeScore,
                        1 => BaseFamilyAndSchemeScore,
                        _ => SchemeOnlyScore,
                    };
                    if (score > bestScore)
                    {
                        bestScore = score;
                        matchedGroup = scheme.bindingGroup;
                        matchedSchemeName = scheme.name;
                    }
                }
            }

            return bestScore;
        }

        private bool TryFindMatchingSchemeForGroups(
            ReadOnlySpan<char> groups,
            InputDeviceFamily targetFamily,
            out InputControlScheme matchedScheme
        )
        {
            var schemes = _asset.controlSchemes;
            for (var i = 0; i < schemes.Count; i++)
            {
                var scheme = schemes[i];
                if (!InputBindingPathRules.ContainsGroup(groups, scheme.bindingGroup.AsSpan()))
                    continue;

                if (DoesSchemeMatchFamily(scheme, targetFamily))
                {
                    matchedScheme = scheme;
                    return true;
                }
            }

            matchedScheme = default;
            return false;
        }

        private InputControlScheme? FindControlScheme(string schemeNameOrGroup)
        {
            var schemes = _asset.controlSchemes;
            for (var i = 0; i < schemes.Count; i++)
            {
                var scheme = schemes[i];
                if (
                    string.Equals(scheme.name, schemeNameOrGroup, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(scheme.bindingGroup, schemeNameOrGroup, StringComparison.OrdinalIgnoreCase)
                )
                {
                    return scheme;
                }
            }

            return null;
        }

        private string ResolveSchemeNameFromGroups(string? groups)
        {
            if (string.IsNullOrWhiteSpace(groups))
                return string.Empty;

            var groupSpan = groups.AsSpan();
            var schemes = _asset.controlSchemes;
            for (var i = 0; i < schemes.Count; i++)
            {
                var scheme = schemes[i];
                if (InputBindingPathRules.ContainsGroup(groupSpan, scheme.bindingGroup.AsSpan()))
                    return scheme.name;
            }

            // スキーム定義に一致しない場合は先頭のグループトークンを返す
            var separatorIndex = groups!.IndexOf(';');
            return separatorIndex >= 0 ? groups.Substring(0, separatorIndex).Trim() : groups.Trim();
        }

        private static bool DoesSchemeMatchFamily(InputControlScheme scheme, InputDeviceFamily targetFamily)
        {
            var requirements = scheme.deviceRequirements;
            for (var i = 0; i < requirements.Count; i++)
            {
                var layout = DefaultInputHintFormatter.ExtractDeviceLayout(requirements[i].controlPath);
                if (DefaultInputHintFormatter.MatchLayoutToFamilyScore(layout, targetFamily) > 0)
                    return true;
            }

            return false;
        }

        private static InputHintKind ClassifyCompositeKind(string? compositePath)
        {
            if (string.IsNullOrWhiteSpace(compositePath))
                return InputHintKind.CompositeOther;

            var trimmed = compositePath!.Trim();
            var paramIndex = trimmed.IndexOf(CompositeParameterPrefix);
            var name = paramIndex >= 0 ? trimmed.Substring(0, paramIndex).Trim() : trimmed;

            if (
                string.Equals(name, Composite2DVector, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, CompositeDpad, StringComparison.OrdinalIgnoreCase)
            )
            {
                return InputHintKind.CompositeVector2;
            }

            if (string.Equals(name, Composite1DAxis, StringComparison.OrdinalIgnoreCase))
                return InputHintKind.CompositeAxis1D;

            if (
                string.Equals(name, CompositeOneModifier, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, CompositeTwoModifiers, StringComparison.OrdinalIgnoreCase)
            )
            {
                return InputHintKind.CompositeChord;
            }

            return InputHintKind.CompositeOther;
        }

        private static int SkipCompositeParts(
            UnityEngine.InputSystem.Utilities.ReadOnlyArray<InputBinding> bindings,
            int compositeIndex
        )
        {
            var next = compositeIndex;
            while (next + 1 < bindings.Count && bindings[next + 1].isPartOfComposite)
            {
                next++;
            }

            return next;
        }

        private readonly struct CacheEntry
        {
            internal readonly int Revision;
            internal readonly InputHint Hint;

            internal CacheEntry(int revision, InputHint hint)
            {
                Revision = revision;
                Hint = hint;
            }
        }
    }
}
