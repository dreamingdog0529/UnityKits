using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;

namespace UnityKits.Input
{
    public sealed class InputBindings
    {
        private const string ScrollDirectionUp = "up";
        private const string ScrollDirectionDown = "down";
        private const string ScrollDirectionLeft = "left";
        private const string ScrollDirectionRight = "right";

        private static readonly Action<ILogger, Exception?> _loadAppliedMessage = LoggerMessage.Define(
            LogLevel.Debug,
            new EventId(1, "LoadApplied"),
            "保存済みのバインディング上書きを適用しました"
        );
        private static readonly Action<ILogger, string, int, string, Exception?> _rebindCompletedMessage =
            LoggerMessage.Define<string, int, string>(
                LogLevel.Information,
                new EventId(2, "RebindCompleted"),
                "バインディングを変更しました: {Action} [{BindingIndex}] -> {NewPath}"
            );
        private static readonly Action<ILogger, string, int, Exception?> _rebindCanceledMessage = LoggerMessage.Define<
            string,
            int
        >(
            LogLevel.Debug,
            new EventId(3, "RebindCanceled"),
            "リバインドがキャンセルされました: {Action} [{BindingIndex}]"
        );
        private static readonly Action<ILogger, string, int, string, Exception?> _rebindConflictMessage =
            LoggerMessage.Define<string, int, string>(
                LogLevel.Warning,
                new EventId(4, "RebindConflict"),
                "バインディングの競合のため付け替えを取り消しました: {Action} [{BindingIndex}] は {Path} と競合します"
            );
        private static readonly Action<ILogger, string, int, string, Exception?> _rebindDeviceMismatchMessage =
            LoggerMessage.Define<string, int, string>(
                LogLevel.Warning,
                new EventId(5, "RebindDeviceMismatch"),
                "デバイスがコントロールスキームに合わないため付け替えを取り消しました: {Action} [{BindingIndex}] への {Path}"
            );
        private static readonly Action<ILogger, Exception?> _loadFailedMessage = LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(6, "LoadFailed"),
            "保存済みのバインディング上書きの読み込みに失敗したため既定バインディングを維持します"
        );
        private static readonly Action<ILogger, string, int, string, Exception?> _rebindDeviceLostMessage =
            LoggerMessage.Define<string, int, string>(
                LogLevel.Debug,
                new EventId(7, "RebindDeviceLost"),
                "割り当てデバイスの切断によりリバインドをキャンセルしました: {Action} [{BindingIndex}] ({DeviceName})"
            );

        private readonly InputService _service;
        private readonly InputActionAsset _asset;
        private readonly IInputBindingStore _store;
        private readonly ILogger<InputService> _logger;
        private InputActionRebindingExtensions.RebindingOperation? _currentOperation;
        private IDisposable? _pressSubscription;
        private Action<InputDevice>? _deviceLostHandler;
        private Action? _disposeActiveOperation;
        private int _batchDepth;
        private List<BindingOverrideEntry>? _batchSnapshot;
        private bool _batchDirty;
        private bool _batchClearedOnly;
        private bool _isRebinding;

        internal InputBindings(
            InputService service,
            InputActionAsset asset,
            IInputBindingStore store,
            ILogger<InputService> logger
        )
        {
            _service = service;
            _asset = asset;
            _store = store;
            _logger = logger;
        }

        internal InputService Service => _service;

        public bool IsRebinding => _isRebinding;

        public event Action? Changed;

        public event Action<bool>? IsRebindingChanged;

        public void Load()
        {
            _service.ThrowIfDisposed();
            ThrowIfRebinding();
            ThrowIfInBatch("バッチ処理の実行中は読み込みできません。");

            var json = _store.LoadOverridesJson();
            if (string.IsNullOrWhiteSpace(json))
                return;

            try
            {
                _asset.LoadBindingOverridesFromJson(json);
            }
            catch (Exception ex)
            {
                _loadFailedMessage(_logger, ex);
                return;
            }

            _loadAppliedMessage(_logger, null);
            Changed?.Invoke();
        }

        public void Save()
        {
            _service.ThrowIfDisposed();

            _store.SaveOverridesJson(_asset.SaveBindingOverridesAsJson());
        }

        public int GetBindingSlotCount(
            InputAction action,
            string? controlScheme = null,
            bool includeCompositeHeaders = true
        )
        {
            _service.ThrowIfDisposed();
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            ValidateAction(action);
            var targetGroup = controlScheme is null ? null : ResolveSchemeBindingGroup(controlScheme);
            var bindings = action.bindings;
            var count = 0;
            for (var i = 0; i < bindings.Count; i++)
            {
                if (MatchesSlotFilter(bindings[i], targetGroup, includeCompositeHeaders))
                    count++;
            }

            return count;
        }

        public int GetBindingSlots(
            InputAction action,
            Span<InputBindingSlot> destination,
            string? controlScheme = null,
            bool includeCompositeHeaders = true
        )
        {
            _service.ThrowIfDisposed();
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            ValidateAction(action);
            var targetGroup = controlScheme is null ? null : ResolveSchemeBindingGroup(controlScheme);
            var bindings = action.bindings;
            var written = 0;
            for (var i = 0; i < bindings.Count && written < destination.Length; i++)
            {
                var binding = bindings[i];
                if (!MatchesSlotFilter(binding, targetGroup, includeCompositeHeaders))
                    continue;

                destination[written++] = CreateBindingSlot(binding, i);
            }

            return written;
        }

        public void GetBindingSlots(
            InputAction action,
            List<InputBindingSlot> destination,
            string? controlScheme = null,
            bool includeCompositeHeaders = true
        )
        {
            _service.ThrowIfDisposed();
            if (action is null)
                throw new ArgumentNullException(nameof(action));
            if (destination is null)
                throw new ArgumentNullException(nameof(destination));

            ValidateAction(action);
            destination.Clear();

            var targetGroup = controlScheme is null ? null : ResolveSchemeBindingGroup(controlScheme);
            var bindings = action.bindings;
            for (var i = 0; i < bindings.Count; i++)
            {
                var binding = bindings[i];
                if (!MatchesSlotFilter(binding, targetGroup, includeCompositeHeaders))
                    continue;

                destination.Add(CreateBindingSlot(binding, i));
            }
        }

        public IReadOnlyList<InputBindingSlot> GetBindingSlots(
            InputAction action,
            string? controlScheme = null,
            bool includeCompositeHeaders = true
        )
        {
            _service.ThrowIfDisposed();
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            ValidateAction(action);

            var targetGroup = controlScheme is null ? null : ResolveSchemeBindingGroup(controlScheme);
            var bindings = action.bindings;
            var count = 0;
            for (var i = 0; i < bindings.Count; i++)
            {
                if (MatchesSlotFilter(bindings[i], targetGroup, includeCompositeHeaders))
                    count++;
            }

            var result = new InputBindingSlot[count];
            var written = 0;
            for (var i = 0; i < bindings.Count; i++)
            {
                var binding = bindings[i];
                if (!MatchesSlotFilter(binding, targetGroup, includeCompositeHeaders))
                    continue;

                result[written++] = CreateBindingSlot(binding, i);
            }

            return result;
        }

        public bool TryGetBindingSlot(InputAction action, int bindingIndex, out InputBindingSlot slot)
        {
            _service.ThrowIfDisposed();
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            ValidateAction(action);

            var bindings = action.bindings;
            if (bindingIndex < 0 || bindingIndex >= bindings.Count)
            {
                slot = default;
                return false;
            }

            slot = CreateBindingSlot(bindings[bindingIndex], bindingIndex);
            return true;
        }

        public void Unbind(InputAction action, int bindingIndex)
        {
            _service.ThrowIfDisposed();
            ThrowIfRebinding();
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            ValidateAction(action);
            ValidateBindingIndex(action, bindingIndex);
            ValidateRebindableBinding(action, bindingIndex);

            var previousOverridePath = action.bindings[bindingIndex].overridePath;
            action.ApplyBindingOverride(bindingIndex, string.Empty);

            if (_batchDepth > 0)
            {
                MarkBatchMutated();
                return;
            }

            try
            {
                Save();
            }
            catch
            {
                if (!_service.IsDisposed && _asset != null)
                    RestoreOverride(action, bindingIndex, previousOverridePath);
                throw;
            }

            Changed?.Invoke();
        }

        public RebindResult SetBinding(
            InputAction action,
            int bindingIndex,
            string path,
            RebindConflictResolution resolution = RebindConflictResolution.Reject,
            RebindConflictScope scope = RebindConflictScope.SameActionMap
        )
        {
            _service.ThrowIfDisposed();
            ThrowIfRebinding();
            if (action is null)
                throw new ArgumentNullException(nameof(action));
            if (path is null)
                throw new ArgumentNullException(nameof(path));
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("バインディングパスが空または空白のみです。", nameof(path));

            ValidateAction(action);
            ValidateBindingIndex(action, bindingIndex);
            ValidateRebindableBinding(action, bindingIndex);
            ValidateConflictResolution(resolution);
            ValidateConflictScope(scope);

            var targetBinding = action.bindings[bindingIndex];
            if (!InputBindingRules.IsDeviceAllowed(_asset, targetBinding, path))
                return new RebindResult.DeviceMismatch(path);

            var previousOverridePath = targetBinding.overridePath;
            var previousEffectivePath = targetBinding.effectivePath;

            if (string.Equals(path, previousEffectivePath, StringComparison.OrdinalIgnoreCase))
            {
                action.ApplyBindingOverride(bindingIndex, path);
                CommitSingleMutation(action, bindingIndex, previousOverridePath);
                return new RebindResult.Completed(path);
            }

            var conflict = InputBindingRules.FindConflict(_asset, action, bindingIndex, path, scope);
            if (conflict is not null)
            {
                if (resolution == RebindConflictResolution.Reject)
                    return new RebindResult.Conflicted(conflict.Value);

                if (resolution == RebindConflictResolution.Swap)
                {
                    var conflictAction = conflict.Value.Action;
                    var conflictIndex = conflict.Value.BindingIndex;
                    var conflictBinding = conflictAction.bindings[conflictIndex];
                    var swapPathForConflict = previousEffectivePath ?? string.Empty;
                    if (
                        !string.IsNullOrEmpty(swapPathForConflict)
                        && !InputBindingRules.IsDeviceAllowed(_asset, conflictBinding, swapPathForConflict)
                    )
                        return new RebindResult.Conflicted(conflict.Value);

                    var conflictPreviousOverridePath = conflictBinding.overridePath;
                    ApplyDualOverrideAtomically(
                        action,
                        bindingIndex,
                        path,
                        previousOverridePath,
                        conflictAction,
                        conflictIndex,
                        swapPathForConflict,
                        conflictPreviousOverridePath
                    );

                    CommitDualMutation(
                        action,
                        bindingIndex,
                        previousOverridePath,
                        conflictAction,
                        conflictIndex,
                        conflictPreviousOverridePath
                    );

                    return new RebindResult.Completed(path) { ResolvedConflict = conflict.Value };
                }

                if (resolution == RebindConflictResolution.Overwrite)
                {
                    var conflictAction = conflict.Value.Action;
                    var conflictIndex = conflict.Value.BindingIndex;
                    var conflictPreviousOverridePath = conflictAction.bindings[conflictIndex].overridePath;

                    ApplyDualOverrideAtomically(
                        action,
                        bindingIndex,
                        path,
                        previousOverridePath,
                        conflictAction,
                        conflictIndex,
                        string.Empty,
                        conflictPreviousOverridePath
                    );

                    CommitDualMutation(
                        action,
                        bindingIndex,
                        previousOverridePath,
                        conflictAction,
                        conflictIndex,
                        conflictPreviousOverridePath
                    );

                    return new RebindResult.Completed(path) { ResolvedConflict = conflict.Value };
                }
            }

            action.ApplyBindingOverride(bindingIndex, path);
            CommitSingleMutation(action, bindingIndex, previousOverridePath);
            return new RebindResult.Completed(path);
        }

        public void Swap(
            InputAction firstAction,
            int firstBindingIndex,
            InputAction secondAction,
            int secondBindingIndex
        )
        {
            _service.ThrowIfDisposed();
            ThrowIfRebinding();
            if (firstAction is null)
                throw new ArgumentNullException(nameof(firstAction));
            if (secondAction is null)
                throw new ArgumentNullException(nameof(secondAction));

            ValidateAction(firstAction);
            ValidateBindingIndex(firstAction, firstBindingIndex);
            ValidateRebindableBinding(firstAction, firstBindingIndex);
            ValidateAction(secondAction);
            ValidateBindingIndex(secondAction, secondBindingIndex);
            ValidateRebindableBinding(secondAction, secondBindingIndex);

            if (ReferenceEquals(firstAction, secondAction) && firstBindingIndex == secondBindingIndex)
                return;

            var firstBinding = firstAction.bindings[firstBindingIndex];
            var secondBinding = secondAction.bindings[secondBindingIndex];
            var firstPreviousOverride = firstBinding.overridePath;
            var secondPreviousOverride = secondBinding.overridePath;
            var firstEffectivePath = firstBinding.effectivePath ?? string.Empty;
            var secondEffectivePath = secondBinding.effectivePath ?? string.Empty;

            if (
                !string.IsNullOrEmpty(secondEffectivePath)
                && !InputBindingRules.IsDeviceAllowed(_asset, firstBinding, secondEffectivePath)
            )
            {
                throw new ArgumentException(
                    $"入れ替え先のパス '{secondEffectivePath}' は指定されたスロットのコントロールスキームに適合しません。",
                    nameof(secondBindingIndex)
                );
            }

            if (
                !string.IsNullOrEmpty(firstEffectivePath)
                && !InputBindingRules.IsDeviceAllowed(_asset, secondBinding, firstEffectivePath)
            )
            {
                throw new ArgumentException(
                    $"入れ替え先のパス '{firstEffectivePath}' は指定されたスロットのコントロールスキームに適合しません。",
                    nameof(firstBindingIndex)
                );
            }

            ApplyDualOverrideAtomically(
                firstAction,
                firstBindingIndex,
                secondEffectivePath,
                firstPreviousOverride,
                secondAction,
                secondBindingIndex,
                firstEffectivePath,
                secondPreviousOverride
            );

            CommitDualMutation(
                firstAction,
                firstBindingIndex,
                firstPreviousOverride,
                secondAction,
                secondBindingIndex,
                secondPreviousOverride
            );
        }

        public RebindBuilder Rebind(InputAction action, int bindingIndex)
        {
            _service.ThrowIfDisposed();
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            ValidateAction(action);
            ValidateBindingIndex(action, bindingIndex);
            ValidateRebindableBinding(action, bindingIndex);

            return new RebindBuilder(this, action, bindingIndex, RebindOptions.Default);
        }

        public ValueTask<RebindResult> RebindAsync(
            InputAction action,
            int bindingIndex,
            CancellationToken cancellationToken = default
        )
        {
            return RebindAsync(action, bindingIndex, RebindOptions.Default, cancellationToken);
        }

        public ValueTask<RebindResult> RebindAsync(
            InputAction action,
            int bindingIndex,
            RebindOptions options,
            CancellationToken cancellationToken = default
        )
        {
            _service.ThrowIfDisposed();
            if (action is null)
                throw new ArgumentNullException(nameof(action));
            if (options is null)
                throw new ArgumentNullException(nameof(options));

            ValidateAction(action);
            ValidateBindingIndex(action, bindingIndex);
            ValidateRebindableBinding(action, bindingIndex);
            ValidateConflictScope(options.ConflictScope);
            ValidateConflictResolution(options.ConflictResolution);

            if (_isRebinding)
                throw new InvalidOperationException("リバインドが既に実行中です。");
            ThrowIfInBatch("バッチ処理の実行中はリバインドを開始できません。");

            if (cancellationToken.IsCancellationRequested)
                return new ValueTask<RebindResult>(Task.FromCanceled<RebindResult>(cancellationToken));

            return RebindCoreAsync(action, bindingIndex, options, cancellationToken);
        }

        public InputBindingConflict? FindConflict(
            InputAction action,
            int bindingIndex,
            RebindConflictScope scope = RebindConflictScope.SameActionMap
        )
        {
            _service.ThrowIfDisposed();
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            ValidateAction(action);
            ValidateBindingIndex(action, bindingIndex);
            ValidateConflictScope(scope);

            return InputBindingRules.FindConflict(_asset, action, bindingIndex, scope);
        }

        public void Reset(InputAction action, int bindingIndex)
        {
            _service.ThrowIfDisposed();
            ThrowIfRebinding();
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            ValidateAction(action);
            ValidateBindingIndex(action, bindingIndex);

            var previousOverridePath = action.bindings[bindingIndex].overridePath;
            action.RemoveBindingOverride(bindingIndex);
            CommitSingleMutation(action, bindingIndex, previousOverridePath);
        }

        public void ResetAction(InputAction action, string? controlScheme = null)
        {
            _service.ThrowIfDisposed();
            ThrowIfRebinding();
            if (action is null)
                throw new ArgumentNullException(nameof(action));

            ValidateAction(action);

            var targetGroup = controlScheme is null ? null : ResolveSchemeBindingGroup(controlScheme);
            var bindings = action.bindings;
            List<BindingOverrideEntry>? previousOverrides = null;
            for (var i = 0; i < bindings.Count; i++)
            {
                var binding = bindings[i];
                if (binding.isComposite || binding.overridePath is null)
                    continue;
                if (
                    targetGroup is not null
                    && !InputBindingPathRules.ContainsGroup(binding.groups.AsSpan(), targetGroup.AsSpan())
                )
                    continue;

                previousOverrides ??= new List<BindingOverrideEntry>();
                previousOverrides.Add(new BindingOverrideEntry(action, i, binding.overridePath));
                action.RemoveBindingOverride(i);
            }

            if (_batchDepth > 0)
            {
                if (previousOverrides is not null)
                    MarkBatchMutated();
                return;
            }

            try
            {
                Save();
            }
            catch
            {
                if (!_service.IsDisposed && _asset != null && previousOverrides is not null)
                    RestoreSnapshot(previousOverrides);

                throw;
            }

            Changed?.Invoke();
        }

        public void ResetScheme(string controlScheme)
        {
            _service.ThrowIfDisposed();
            ThrowIfRebinding();
            if (controlScheme is null)
                throw new ArgumentNullException(nameof(controlScheme));
            if (string.IsNullOrWhiteSpace(controlScheme))
                throw new ArgumentException("コントロールスキーム名が空または空白のみです。", nameof(controlScheme));

            var targetGroup = ResolveSchemeBindingGroup(controlScheme);
            List<BindingOverrideEntry>? previousOverrides = null;

            var maps = _asset.actionMaps;
            for (var m = 0; m < maps.Count; m++)
            {
                var actions = maps[m].actions;
                for (var a = 0; a < actions.Count; a++)
                {
                    var action = actions[a];
                    var bindings = action.bindings;
                    for (var i = 0; i < bindings.Count; i++)
                    {
                        var binding = bindings[i];
                        if (binding.isComposite || binding.overridePath is null)
                            continue;
                        if (!InputBindingPathRules.ContainsGroup(binding.groups.AsSpan(), targetGroup.AsSpan()))
                            continue;

                        previousOverrides ??= new List<BindingOverrideEntry>();
                        previousOverrides.Add(new BindingOverrideEntry(action, i, binding.overridePath));
                        action.RemoveBindingOverride(i);
                    }
                }
            }

            if (_batchDepth > 0)
            {
                if (previousOverrides is not null)
                    MarkBatchMutated();
                return;
            }

            try
            {
                Save();
            }
            catch
            {
                if (!_service.IsDisposed && _asset != null && previousOverrides is not null)
                    RestoreSnapshot(previousOverrides);

                throw;
            }

            Changed?.Invoke();
        }

        public void ResetAll()
        {
            _service.ThrowIfDisposed();
            ThrowIfRebinding();

            if (_batchDepth > 0)
            {
                _asset.RemoveAllBindingOverrides();
                MarkBatchResetAll();
                return;
            }

            var previousSnapshot = CaptureSnapshot();
            _asset.RemoveAllBindingOverrides();
            try
            {
                _store.Clear();
            }
            catch
            {
                if (!_service.IsDisposed && _asset != null)
                    RestoreSnapshot(previousSnapshot);

                throw;
            }

            Changed?.Invoke();
        }

        public IDisposable BeginBatch()
        {
            _service.ThrowIfDisposed();
            ThrowIfRebinding();

            if (_batchDepth == 0)
            {
                _batchSnapshot = CaptureSnapshot();
                _batchDirty = false;
                _batchClearedOnly = false;
            }

            _batchDepth++;
            return new BindingBatchScope(this);
        }

        internal void DisposeInternal()
        {
            _disposeActiveOperation?.Invoke();
            if (_deviceLostHandler is not null)
            {
                _service.Devices.DeviceLost -= _deviceLostHandler;
                _deviceLostHandler = null;
            }

            _pressSubscription?.Dispose();
            _pressSubscription = null;
            _currentOperation?.Dispose();
            _currentOperation = null;
            _disposeActiveOperation = null;
            _batchDepth = 0;
            _batchSnapshot = null;
            _batchDirty = false;
            _batchClearedOnly = false;
            _isRebinding = false;
            Changed = null;
            IsRebindingChanged = null;
        }

        private void CommitSingleMutation(InputAction action, int bindingIndex, string? previousOverridePath)
        {
            if (_batchDepth > 0)
            {
                MarkBatchMutated();
                return;
            }

            try
            {
                Save();
            }
            catch
            {
                if (!_service.IsDisposed && _asset != null)
                    RestoreOverride(action, bindingIndex, previousOverridePath);
                throw;
            }

            Changed?.Invoke();
        }

        private void CommitDualMutation(
            InputAction firstAction,
            int firstBindingIndex,
            string? firstPreviousOverridePath,
            InputAction secondAction,
            int secondBindingIndex,
            string? secondPreviousOverridePath
        )
        {
            if (_batchDepth > 0)
            {
                MarkBatchMutated();
                return;
            }

            try
            {
                Save();
            }
            catch
            {
                if (!_service.IsDisposed && _asset != null)
                {
                    RestoreOverride(firstAction, firstBindingIndex, firstPreviousOverridePath);
                    RestoreOverride(secondAction, secondBindingIndex, secondPreviousOverridePath);
                }

                throw;
            }

            Changed?.Invoke();
        }

        private static void ApplyDualOverrideAtomically(
            InputAction firstAction,
            int firstBindingIndex,
            string firstNewPath,
            string? firstPreviousOverridePath,
            InputAction secondAction,
            int secondBindingIndex,
            string secondNewPath,
            string? secondPreviousOverridePath
        )
        {
            firstAction.ApplyBindingOverride(firstBindingIndex, firstNewPath);
            try
            {
                secondAction.ApplyBindingOverride(secondBindingIndex, secondNewPath);
            }
            catch
            {
                RestoreOverride(firstAction, firstBindingIndex, firstPreviousOverridePath);
                RestoreOverride(secondAction, secondBindingIndex, secondPreviousOverridePath);
                throw;
            }
        }

        private void MarkBatchMutated()
        {
            _batchDirty = true;
            _batchClearedOnly = false;
        }

        private void MarkBatchResetAll()
        {
            _batchDirty = true;
            _batchClearedOnly = true;
        }

        private void EndBatchScope()
        {
            if (_batchDepth <= 0)
                return;

            _batchDepth--;
            if (_batchDepth > 0)
                return;

            var snapshot = _batchSnapshot;
            var isDirty = _batchDirty;
            var clearedOnly = _batchClearedOnly;
            _batchSnapshot = null;
            _batchDirty = false;
            _batchClearedOnly = false;

            if (!isDirty || _service.IsDisposed || _asset == null)
                return;

            try
            {
                if (clearedOnly)
                    _store.Clear();
                else
                    Save();
            }
            catch
            {
                if (!_service.IsDisposed && _asset != null && snapshot is not null)
                    RestoreSnapshot(snapshot);
                throw;
            }

            Changed?.Invoke();
        }

        private static bool MatchesSlotFilter(InputBinding binding, string? targetGroup, bool includeCompositeHeaders)
        {
            if (!includeCompositeHeaders && binding.isComposite)
                return false;

            if (targetGroup is null)
                return true;

            if (binding.isComposite)
                return true;

            return InputBindingPathRules.ContainsGroup(binding.groups.AsSpan(), targetGroup.AsSpan());
        }

        private List<BindingOverrideEntry> CaptureSnapshot()
        {
            var entries = new List<BindingOverrideEntry>();
            var maps = _asset.actionMaps;
            for (var m = 0; m < maps.Count; m++)
            {
                var actions = maps[m].actions;
                for (var a = 0; a < actions.Count; a++)
                {
                    var action = actions[a];
                    var bindings = action.bindings;
                    for (var i = 0; i < bindings.Count; i++)
                    {
                        if (bindings[i].isComposite)
                            continue;

                        entries.Add(new BindingOverrideEntry(action, i, bindings[i].overridePath));
                    }
                }
            }

            return entries;
        }

        private static void RestoreSnapshot(List<BindingOverrideEntry> snapshot)
        {
            for (var i = 0; i < snapshot.Count; i++)
            {
                var entry = snapshot[i];
                RestoreOverride(entry.Action, entry.BindingIndex, entry.OverridePath);
            }
        }

        private string ResolveSchemeBindingGroup(string controlScheme)
        {
            var schemes = _asset.controlSchemes;
            for (var i = 0; i < schemes.Count; i++)
            {
                if (string.Equals(schemes[i].name, controlScheme, StringComparison.OrdinalIgnoreCase))
                    return string.IsNullOrEmpty(schemes[i].bindingGroup) ? controlScheme : schemes[i].bindingGroup;
            }

            return controlScheme;
        }

        private async ValueTask<RebindResult> RebindCoreAsync(
            InputAction action,
            int bindingIndex,
            RebindOptions options,
            CancellationToken cancellationToken
        )
        {
            _isRebinding = true;
            var notifiedRebinding = false;
            InputActionRebindingExtensions.RebindingOperation? operation = null;

            try
            {
                var targetBinding = action.bindings[bindingIndex];
                var previousOverridePath = targetBinding.overridePath;
                var previousEffectivePath = targetBinding.effectivePath;
                var wasMapInActiveMaps = IsMapInActiveMaps(action.actionMap);
                var isAssignedMode = _service.Devices.Mode == InputDeviceMode.Assigned;

                IDisposable? suppressScope = null;
                var wasActionEnabled = false;
                if (options.SuppressInput)
                {
                    suppressScope = _service.Suppress();
                    // InputService 管理外で直接有効化されたアクションが渡された場合もリバインド開始が失敗しないよう一時無効化する
                    if (action.enabled)
                    {
                        wasActionEnabled = true;
                        action.Disable();
                    }
                }
                else
                {
                    wasActionEnabled = action.enabled;
                    action.Disable();
                }

                var completion = new TaskCompletionSource<RebindResult>();
                var syncContext = SynchronizationContext.Current;
                var mainThreadId = Environment.CurrentManagedThreadId;
                string? mismatchPath = null;
                BindingOverrideEntry? resolvedConflictRollback = null;
                var canceledByToken = 0;
                var canceledByDispose = 0;
                var finished = 0;

                try
                {
                    operation = action.PerformInteractiveRebinding(bindingIndex);

                    var excludedControls = options.ExcludedControls;
                    if (excludedControls is not null)
                    {
                        for (var i = 0; i < excludedControls.Count; i++)
                        {
                            var excludedControl = excludedControls[i];
                            if (!string.IsNullOrWhiteSpace(excludedControl))
                                operation.WithControlsExcluding(excludedControl);
                        }
                    }

                    var cancelControlPath = string.IsNullOrWhiteSpace(options.CancelControlPath)
                        ? null
                        : options.CancelControlPath;

                    // Assigned モードでは RebindingOperation 標準のキャンセル監視が他プレイヤーの同種デバイスも拾うため、
                    // ここでは無効化して deviceId 検証付きの onAnyButtonPress / OnPotentialMatch 側で処理する。
                    // AnyDevice モードでは非 Button アクションへ Escape が自動設定されるのを防ぐため null 時も空文字を明示する。
                    operation.WithCancelingThrough(isAssignedMode ? string.Empty : (cancelControlPath ?? string.Empty));

                    // Assigned モードで既定の待機時間(OnMatchWaitForAnother > 0)が残っていると、他プレイヤーのデバイス入力で
                    // OnPotentialMatch 実行前に m_LastMatchTime が記録され、候補全削除後も OnAfterUpdate で 0 候補完了してしまうため 0 にする。
                    if (isAssignedMode)
                        operation.OnMatchWaitForAnother(0f);

                    // スクロール方向コントロールは AxisControl のため、Button 既定制限を緩めて許可する
                    if (options.PreferScrollWheelDirections)
                        operation.WithExpectedControlType("Axis");

                    options.ConfigureOperation?.Invoke(operation);

                    if (isAssignedMode || options.PreferScrollWheelDirections)
                    {
                        operation.OnPotentialMatch(op =>
                        {
                            if (isAssignedMode)
                            {
                                for (var i = op.candidates.Count - 1; i >= 0; i--)
                                {
                                    var candidate = op.candidates[i];
                                    if (!_service.Devices.IsDeviceAllowedForRebind(candidate.device))
                                        op.RemoveCandidate(candidate);
                                }

                                if (op.candidates.Count == 0)
                                    return;

                                if (cancelControlPath is not null)
                                {
                                    for (var i = 0; i < op.candidates.Count; i++)
                                    {
                                        if (InputControlPath.Matches(cancelControlPath, op.candidates[i]))
                                        {
                                            op.Cancel();
                                            return;
                                        }
                                    }
                                }
                            }

                            if (options.PreferScrollWheelDirections && op.candidates.Count > 1)
                                PreferScrollWheelDirectionCandidates(op);

                            if (isAssignedMode)
                                op.Complete();
                        });
                    }

                    operation
                        .OnCancel(op =>
                        {
                            if (Interlocked.Exchange(ref finished, 1) != 0)
                                return;

                            try
                            {
                                CleanupOperationResources(
                                    op,
                                    action,
                                    suppressScope,
                                    wasActionEnabled,
                                    wasMapInActiveMaps
                                );

                                if (Volatile.Read(ref canceledByToken) != 0)
                                {
                                    completion.TrySetCanceled(cancellationToken);
                                    return;
                                }

                                if (Volatile.Read(ref canceledByDispose) != 0)
                                {
                                    completion.TrySetCanceled();
                                    return;
                                }

                                var mismatch = mismatchPath;
                                if (mismatch is not null)
                                {
                                    _rebindDeviceMismatchMessage(_logger, action.name, bindingIndex, mismatch, null);
                                    completion.TrySetResult(new RebindResult.DeviceMismatch(mismatch));
                                    return;
                                }

                                _rebindCanceledMessage(_logger, action.name, bindingIndex, null);
                                completion.TrySetResult(RebindResult.Canceled.Instance);
                            }
                            catch (Exception ex)
                            {
                                if (ReferenceEquals(_currentOperation, op))
                                    CleanupOperationResources(
                                        op,
                                        action,
                                        suppressScope,
                                        wasActionEnabled,
                                        wasMapInActiveMaps
                                    );

                                completion.TrySetException(ex);
                            }
                        })
                        .OnComplete(op =>
                        {
                            if (Interlocked.Exchange(ref finished, 1) != 0)
                                return;

                            try
                            {
                                var newPath = action.bindings[bindingIndex].effectivePath;

                                if (string.IsNullOrEmpty(newPath))
                                {
                                    RestoreOverride(action, bindingIndex, previousOverridePath);
                                    CleanupOperationResources(
                                        op,
                                        action,
                                        suppressScope,
                                        wasActionEnabled,
                                        wasMapInActiveMaps
                                    );
                                    _rebindCanceledMessage(_logger, action.name, bindingIndex, null);
                                    completion.TrySetResult(RebindResult.Canceled.Instance);
                                    return;
                                }

                                // 既存の重なりを競合と誤判定しないため、同じ入力への付け替えは競合検査へ進めない
                                if (string.Equals(newPath, previousEffectivePath, StringComparison.OrdinalIgnoreCase))
                                {
                                    CleanupOperationResources(
                                        op,
                                        action,
                                        suppressScope,
                                        wasActionEnabled,
                                        wasMapInActiveMaps
                                    );
                                    completion.TrySetResult(new RebindResult.Completed(newPath));
                                    return;
                                }

                                var selectedControl = op.selectedControl;
                                var isAllowed = selectedControl is not null
                                    ? InputBindingRules.IsControlAllowed(_asset, targetBinding, selectedControl)
                                    : InputBindingRules.IsDeviceAllowed(_asset, targetBinding, newPath);
                                if (!isAllowed)
                                {
                                    RestoreOverride(action, bindingIndex, previousOverridePath);
                                    CleanupOperationResources(
                                        op,
                                        action,
                                        suppressScope,
                                        wasActionEnabled,
                                        wasMapInActiveMaps
                                    );
                                    _rebindDeviceMismatchMessage(_logger, action.name, bindingIndex, newPath, null);
                                    completion.TrySetResult(new RebindResult.DeviceMismatch(newPath));
                                    return;
                                }

                                var conflict = InputBindingRules.FindConflict(
                                    _asset,
                                    action,
                                    bindingIndex,
                                    options.ConflictScope
                                );
                                if (conflict is not null)
                                {
                                    if (options.ConflictResolution == RebindConflictResolution.Reject)
                                    {
                                        RestoreOverride(action, bindingIndex, previousOverridePath);
                                        CleanupOperationResources(
                                            op,
                                            action,
                                            suppressScope,
                                            wasActionEnabled,
                                            wasMapInActiveMaps
                                        );
                                        _rebindConflictMessage(
                                            _logger,
                                            action.name,
                                            bindingIndex,
                                            conflict.Value.Path,
                                            null
                                        );
                                        completion.TrySetResult(new RebindResult.Conflicted(conflict.Value));
                                        return;
                                    }

                                    if (options.ConflictResolution == RebindConflictResolution.Swap)
                                    {
                                        var conflictAction = conflict.Value.Action;
                                        var conflictIndex = conflict.Value.BindingIndex;
                                        var conflictBinding = conflictAction.bindings[conflictIndex];
                                        var swapPathForConflict = previousEffectivePath ?? string.Empty;
                                        if (
                                            !string.IsNullOrEmpty(swapPathForConflict)
                                            && !InputBindingRules.IsDeviceAllowed(
                                                _asset,
                                                conflictBinding,
                                                swapPathForConflict
                                            )
                                        )
                                        {
                                            RestoreOverride(action, bindingIndex, previousOverridePath);
                                            CleanupOperationResources(
                                                op,
                                                action,
                                                suppressScope,
                                                wasActionEnabled,
                                                wasMapInActiveMaps
                                            );
                                            _rebindConflictMessage(
                                                _logger,
                                                action.name,
                                                bindingIndex,
                                                conflict.Value.Path,
                                                null
                                            );
                                            completion.TrySetResult(new RebindResult.Conflicted(conflict.Value));
                                            return;
                                        }

                                        resolvedConflictRollback = new BindingOverrideEntry(
                                            conflictAction,
                                            conflictIndex,
                                            conflictBinding.overridePath
                                        );
                                        conflictAction.ApplyBindingOverride(conflictIndex, swapPathForConflict);

                                        CleanupOperationResources(
                                            op,
                                            action,
                                            suppressScope,
                                            wasActionEnabled,
                                            wasMapInActiveMaps
                                        );
                                        completion.TrySetResult(
                                            new RebindResult.Completed(newPath) { ResolvedConflict = conflict.Value }
                                        );
                                        return;
                                    }

                                    if (options.ConflictResolution == RebindConflictResolution.Overwrite)
                                    {
                                        var conflictAction = conflict.Value.Action;
                                        var conflictIndex = conflict.Value.BindingIndex;
                                        resolvedConflictRollback = new BindingOverrideEntry(
                                            conflictAction,
                                            conflictIndex,
                                            conflictAction.bindings[conflictIndex].overridePath
                                        );
                                        conflictAction.ApplyBindingOverride(conflictIndex, string.Empty);

                                        CleanupOperationResources(
                                            op,
                                            action,
                                            suppressScope,
                                            wasActionEnabled,
                                            wasMapInActiveMaps
                                        );
                                        completion.TrySetResult(
                                            new RebindResult.Completed(newPath) { ResolvedConflict = conflict.Value }
                                        );
                                        return;
                                    }
                                }

                                CleanupOperationResources(
                                    op,
                                    action,
                                    suppressScope,
                                    wasActionEnabled,
                                    wasMapInActiveMaps
                                );
                                completion.TrySetResult(new RebindResult.Completed(newPath));
                            }
                            catch (Exception ex)
                            {
                                if (!_service.IsDisposed)
                                {
                                    RestoreOverride(action, bindingIndex, previousOverridePath);
                                    if (resolvedConflictRollback is not null)
                                    {
                                        var rollback = resolvedConflictRollback.Value;
                                        RestoreOverride(rollback.Action, rollback.BindingIndex, rollback.OverridePath);
                                    }
                                }

                                if (ReferenceEquals(_currentOperation, op))
                                    CleanupOperationResources(
                                        op,
                                        action,
                                        suppressScope,
                                        wasActionEnabled,
                                        wasMapInActiveMaps
                                    );

                                completion.TrySetException(ex);
                            }
                        });

                    _currentOperation = operation;
                    notifiedRebinding = true;
                    IsRebindingChanged?.Invoke(true);
                    _disposeActiveOperation = () =>
                    {
                        if (Volatile.Read(ref finished) != 0)
                            return;

                        Interlocked.Exchange(ref canceledByDispose, 1);
                        operation.Cancel();
                    };

                    if (isAssignedMode)
                    {
                        _deviceLostHandler = lostDevice =>
                        {
                            if (Volatile.Read(ref finished) != 0)
                                return;

                            _rebindDeviceLostMessage(_logger, action.name, bindingIndex, lostDevice.name, null);
                            operation.Cancel();
                        };
                        _service.Devices.DeviceLost += _deviceLostHandler;
                    }

                    _pressSubscription = InputSystem.onAnyButtonPress.Call(control =>
                    {
                        if (isAssignedMode && !_service.Devices.IsDeviceAllowedForRebind(control.device))
                            return;

                        // キャンセル操作はスキームによらず操作側が取り消すため、不一致には分類しない
                        if (cancelControlPath is not null && InputControlPath.Matches(cancelControlPath, control))
                        {
                            if (isAssignedMode)
                                operation.Cancel();
                            return;
                        }

                        if (IsExcludedControl(excludedControls, control))
                            return;
                        if (InputBindingRules.IsControlAllowed(_asset, targetBinding, control))
                            return;

                        mismatchPath = InputBindingRules.ToBindingPath(control);
                        operation.Cancel();
                    });

                    operation.Start();
                }
                catch
                {
                    if (Interlocked.Exchange(ref finished, 1) == 0)
                        CleanupOperationResources(
                            operation,
                            action,
                            suppressScope,
                            wasActionEnabled,
                            wasMapInActiveMaps
                        );

                    throw;
                }

                void CancelFromToken()
                {
                    if (Volatile.Read(ref finished) != 0)
                        return;

                    Interlocked.Exchange(ref canceledByToken, 1);
                    operation.Cancel();
                }

                RebindResult result;
                using (
                    cancellationToken.Register(() =>
                    {
                        if (Volatile.Read(ref finished) != 0)
                            return;

                        if (syncContext is not null && Environment.CurrentManagedThreadId != mainThreadId)
                        {
                            syncContext.Post(_ => CancelFromToken(), null);
                        }
                        else
                        {
                            CancelFromToken();
                        }
                    })
                )
                {
                    result = await completion.Task;
                }

                // InputSystem の onEvent / onAfterUpdate コールバック内で呼び出し元を同期再開すると、
                // RebindingOperation の後処理完了前かつ InputManager.OnUpdate 実行中に後続のリバインドや
                // イベント投入が走り再入不整合を起こすため、次フレームの Update へ抜けてから結果を返す。
                await UnityEngine.Awaitable.NextFrameAsync(CancellationToken.None);

                if (_service.IsDisposed)
                {
                    if (_asset != null)
                    {
                        RestoreOverride(action, bindingIndex, previousOverridePath);
                        if (resolvedConflictRollback is not null)
                        {
                            var rollback = resolvedConflictRollback.Value;
                            RestoreOverride(rollback.Action, rollback.BindingIndex, rollback.OverridePath);
                        }
                    }

                    throw new OperationCanceledException();
                }

                if (result is RebindResult.Completed completed)
                {
                    try
                    {
                        Save();
                    }
                    catch
                    {
                        if (!_service.IsDisposed && _asset != null)
                        {
                            RestoreOverride(action, bindingIndex, previousOverridePath);
                            if (resolvedConflictRollback is not null)
                            {
                                var rollback = resolvedConflictRollback.Value;
                                RestoreOverride(rollback.Action, rollback.BindingIndex, rollback.OverridePath);
                            }
                        }

                        throw;
                    }

                    _isRebinding = false;
                    if (notifiedRebinding)
                    {
                        notifiedRebinding = false;
                        if (!_service.IsDisposed)
                            IsRebindingChanged?.Invoke(false);
                    }

                    _rebindCompletedMessage(_logger, action.name, bindingIndex, completed.Path, null);
                    Changed?.Invoke();
                }

                return result;
            }
            finally
            {
                operation?.Dispose();
                _isRebinding = false;
                if (notifiedRebinding && !_service.IsDisposed)
                    IsRebindingChanged?.Invoke(false);
            }
        }

        private void CleanupOperationResources(
            InputActionRebindingExtensions.RebindingOperation? operation,
            InputAction action,
            IDisposable? suppressScope,
            bool wasActionEnabled,
            bool wasMapInActiveMaps
        )
        {
            if (operation is not null && ReferenceEquals(_currentOperation, operation))
            {
                _currentOperation = null;
                _disposeActiveOperation = null;
            }

            if (_deviceLostHandler is not null)
            {
                _service.Devices.DeviceLost -= _deviceLostHandler;
                _deviceLostHandler = null;
            }

            _pressSubscription?.Dispose();
            _pressSubscription = null;

            // RebindingOperation の OnPotentialMatch / OnCancel / OnComplete 実行中に Dispose() を呼ぶと、
            // 呼び出し元の OnEvent が内部 NativeArray を参照して ObjectDisposedException になるため、
            // 破棄は RebindAsync の finally ブロックへ遅延させる。
            suppressScope?.Dispose();

            if (wasActionEnabled && ShouldReenableAction(action, wasMapInActiveMaps))
                action.Enable();
        }

        private bool ShouldReenableAction(InputAction action, bool wasMapInActiveMaps)
        {
            if (_service.IsDisposed)
                return false;

            if (!wasMapInActiveMaps)
                return true;

            return !_service.IsSuppressed && IsMapInActiveMaps(action.actionMap);
        }

        private bool IsMapInActiveMaps(InputActionMap? actionMap)
        {
            if (actionMap is null)
                return false;

            var activeMaps = _service.ActiveMaps;
            for (var i = 0; i < activeMaps.Count; i++)
            {
                if (ReferenceEquals(activeMaps[i], actionMap))
                    return true;
            }

            return false;
        }

        private void ThrowIfRebinding()
        {
            if (_isRebinding)
                throw new InvalidOperationException("リバインドの実行中は操作できません。");
        }

        private void ThrowIfInBatch(string message)
        {
            if (_batchDepth > 0)
                throw new InvalidOperationException(message);
        }

        private void ValidateAction(InputAction action)
        {
            if (!ReferenceEquals(action.actionMap?.asset, _asset))
                throw new ArgumentException(
                    "指定されたアクションはこのサービスのアセットに属していません。",
                    nameof(action)
                );
        }

        private static InputBindingSlot CreateBindingSlot(InputBinding binding, int bindingIndex)
        {
            var effectivePath = binding.effectivePath ?? string.Empty;
            var defaultPath = binding.path ?? string.Empty;
            var isComposite = binding.isComposite;
            var isPartOfComposite = binding.isPartOfComposite;

            return new InputBindingSlot(
                BindingIndex: bindingIndex,
                EffectivePath: effectivePath,
                DefaultPath: defaultPath,
                IsOverridden: binding.overridePath is not null,
                IsUnbound: !isComposite && string.IsNullOrEmpty(effectivePath),
                IsComposite: isComposite,
                IsPartOfComposite: isPartOfComposite,
                PartName: isPartOfComposite ? (binding.name ?? string.Empty) : string.Empty,
                Groups: binding.groups ?? string.Empty,
                IsRebindable: !isComposite
            );
        }

        private static void PreferScrollWheelDirectionCandidates(
            InputActionRebindingExtensions.RebindingOperation operation
        )
        {
            var hasScrollDirection = false;
            for (var i = 0; i < operation.candidates.Count; i++)
            {
                if (IsScrollWheelDirectionControl(operation.candidates[i]))
                {
                    hasScrollDirection = true;
                    break;
                }
            }

            if (!hasScrollDirection)
                return;

            for (var i = operation.candidates.Count - 1; i >= 0; i--)
            {
                var candidate = operation.candidates[i];
                if (!IsScrollWheelDirectionControl(candidate) && IsScrollWheelControl(candidate))
                    operation.RemoveCandidate(candidate);
            }
        }

        private static bool IsScrollWheelControl(InputControl control)
        {
            return control.device is Mouse mouse
                && (ReferenceEquals(control, mouse.scroll) || ReferenceEquals(control.parent, mouse.scroll));
        }

        private static bool IsScrollWheelDirectionControl(InputControl control)
        {
            if (control.device is not Mouse mouse || !ReferenceEquals(control.parent, mouse.scroll))
                return false;

            var name = control.name;
            return string.Equals(name, ScrollDirectionUp, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, ScrollDirectionDown, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, ScrollDirectionLeft, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, ScrollDirectionRight, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsExcludedControl(IReadOnlyList<string>? excludedControls, InputControl control)
        {
            if (excludedControls is null)
                return false;

            for (var i = 0; i < excludedControls.Count; i++)
            {
                var excluded = excludedControls[i];
                if (!string.IsNullOrWhiteSpace(excluded) && InputControlPath.Matches(excluded, control))
                    return true;
            }

            return false;
        }

        private static void RestoreOverride(InputAction action, int bindingIndex, string? previousOverridePath)
        {
            if (previousOverridePath is null)
            {
                action.RemoveBindingOverride(bindingIndex);
            }
            else
            {
                action.ApplyBindingOverride(bindingIndex, previousOverridePath);
            }
        }

        private static void ValidateBindingIndex(InputAction action, int bindingIndex)
        {
            if (bindingIndex < 0 || bindingIndex >= action.bindings.Count)
                throw new ArgumentOutOfRangeException(
                    nameof(bindingIndex),
                    bindingIndex,
                    "バインディングの範囲外です。"
                );
        }

        private static void ValidateRebindableBinding(InputAction action, int bindingIndex)
        {
            if (action.bindings[bindingIndex].isComposite)
                throw new ArgumentException(
                    "コンポジット自体は付け替えできません。構成要素のバインディングを指定してください。",
                    nameof(bindingIndex)
                );
        }

        private static void ValidateConflictScope(RebindConflictScope scope)
        {
            if (scope is not (RebindConflictScope.SameActionMap or RebindConflictScope.EntireAsset))
                throw new ArgumentOutOfRangeException(nameof(scope), scope, "未定義の競合走査範囲が指定されました。");
        }

        private static void ValidateConflictResolution(RebindConflictResolution resolution)
        {
            if (
                resolution
                is not (
                    RebindConflictResolution.Reject
                    or RebindConflictResolution.Swap
                    or RebindConflictResolution.Overwrite
                    or RebindConflictResolution.Allow
                )
            )
                throw new ArgumentOutOfRangeException(
                    nameof(resolution),
                    resolution,
                    "未定義の競合解決方針が指定されました。"
                );
        }

        internal readonly struct BindingOverrideEntry
        {
            internal BindingOverrideEntry(InputAction action, int bindingIndex, string? overridePath)
            {
                Action = action;
                BindingIndex = bindingIndex;
                OverridePath = overridePath;
            }

            internal InputAction Action { get; }

            internal int BindingIndex { get; }

            internal string? OverridePath { get; }
        }

        private sealed class BindingBatchScope : IDisposable
        {
            private InputBindings? _owner;

            internal BindingBatchScope(InputBindings owner)
            {
                _owner = owner;
            }

            public void Dispose()
            {
                var owner = Interlocked.Exchange(ref _owner, null);
                owner?.EndBatchScope();
            }
        }
    }
}
