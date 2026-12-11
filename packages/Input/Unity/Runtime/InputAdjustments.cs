using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityKits.Input.OnScreenControls;

namespace UnityKits.Input
{
    public sealed class InputAdjustments
    {
        private const float DefaultVibrationScale = 1.0f;
        private const float NoOuterBoostFactor = 0.0f;
        private const string ActionKeySeparator = "/";

        private static readonly Action<
            Microsoft.Extensions.Logging.ILogger,
            float,
            float,
            Exception?
        > _globalDeadzoneConflictMessage = LoggerMessage.Define<float, float>(
            LogLevel.Warning,
            new EventId(10, "GlobalDeadzoneConflict"),
            "InputSystem.settings の既定デッドゾーン min={DefaultMin}, max={DefaultMax} が InputAdjustments の設定より狭いため、二重デッドゾーンが発生する可能性があります。スティックバインディングに StickDeadzone(min=0,max=1) を設定することを推奨します。"
        );

        private readonly InputService _service;
        private readonly InputActionAsset _asset;
        private readonly IInputAdjustmentStore? _store;
        private readonly ILogger<InputService> _logger;
        private readonly Action _onAfterUpdate;
        private readonly Dictionary<string, AimContextSettings> _aimContexts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ButtonActivationMode> _buttonModes = new(StringComparer.Ordinal);
        private readonly List<AimContextScope> _aimContextStack = new();

        private StickSettings _lookStick = StickSettings.LookDefault;
        private StickSettings _moveStick = StickSettings.MoveDefault;
        private PointerSettings _mouseLook = PointerSettings.Default;
        private TriggerSettings _leftTrigger = TriggerSettings.Default;
        private TriggerSettings _rightTrigger = TriggerSettings.Default;
        private float _globalAdsMultiplier = AimContextSettings.DefaultSensitivityMultiplier;
        private bool _usePerContextAimMultipliers;
        private string? _baseAimContext;
        private bool _vibrationEnabled = true;
        private float _vibrationScale = DefaultVibrationScale;
        private bool _hasUnsavedChanges;
        private bool _hasWarnedGlobalDeadzoneConflict;
        private bool _disposed;

        internal InputAdjustments(
            InputService service,
            InputActionAsset asset,
            IInputAdjustmentStore? store,
            ILogger<InputService> logger
        )
        {
            _service = service;
            _asset = asset;
            _store = store;
            _logger = logger;
            _onAfterUpdate = OnAfterUpdate;

            InputSystem.onAfterUpdate += _onAfterUpdate;
            WarnIfGlobalDeadzoneConflicts();
        }

        internal Func<double>? TimeProvider { get; set; }

        internal InputService Service => _service;

        public StickSettings LookStick
        {
            get => _lookStick;
            set
            {
                _service.ThrowIfDisposed();
                var normalized = value.Normalized();
                if (normalized == _lookStick)
                    return;

                _lookStick = normalized;
                WarnIfGlobalDeadzoneConflicts();
                MarkDirtyAndNotify();
            }
        }

        public StickSettings MoveStick
        {
            get => _moveStick;
            set
            {
                _service.ThrowIfDisposed();
                var normalized = value.Normalized();
                if (normalized == _moveStick)
                    return;

                _moveStick = normalized;
                WarnIfGlobalDeadzoneConflicts();
                MarkDirtyAndNotify();
            }
        }

        public PointerSettings MouseLook
        {
            get => _mouseLook;
            set
            {
                _service.ThrowIfDisposed();
                var normalized = value.Normalized();
                if (normalized == _mouseLook)
                    return;

                _mouseLook = normalized;
                MarkDirtyAndNotify();
            }
        }

        public TriggerSettings LeftTrigger
        {
            get => _leftTrigger;
            set
            {
                _service.ThrowIfDisposed();
                var normalized = value.Normalized();
                if (normalized == _leftTrigger)
                    return;

                _leftTrigger = normalized;
                MarkDirtyAndNotify();
            }
        }

        public TriggerSettings RightTrigger
        {
            get => _rightTrigger;
            set
            {
                _service.ThrowIfDisposed();
                var normalized = value.Normalized();
                if (normalized == _rightTrigger)
                    return;

                _rightTrigger = normalized;
                MarkDirtyAndNotify();
            }
        }

        public float GlobalAdsMultiplier
        {
            get => _globalAdsMultiplier;
            set
            {
                _service.ThrowIfDisposed();
                var clamped = InputAdjustmentMath.ValidateAndClamp(
                    value,
                    InputAdjustmentMath.MinAimMultiplier,
                    InputAdjustmentMath.MaxAimMultiplier,
                    nameof(value)
                );
                if (clamped == _globalAdsMultiplier)
                    return;

                _globalAdsMultiplier = clamped;
                MarkDirtyAndNotify();
            }
        }

        public bool UsePerContextAimMultipliers
        {
            get => _usePerContextAimMultipliers;
            set
            {
                _service.ThrowIfDisposed();
                if (value == _usePerContextAimMultipliers)
                    return;

                _usePerContextAimMultipliers = value;
                MarkDirtyAndNotify();
            }
        }

        public string? ActiveAimContext =>
            _aimContextStack.Count > 0 ? _aimContextStack[_aimContextStack.Count - 1].Name : _baseAimContext;

        public bool VibrationEnabled
        {
            get => _vibrationEnabled;
            set
            {
                _service.ThrowIfDisposed();
                if (value == _vibrationEnabled)
                    return;

                _vibrationEnabled = value;
                if (!_vibrationEnabled)
                    _service.Devices.StopHaptics();
                MarkDirtyAndNotify();
            }
        }

        public float VibrationScale
        {
            get => _vibrationScale;
            set
            {
                _service.ThrowIfDisposed();
                var clamped = InputAdjustmentMath.ValidateAndClamp(
                    value,
                    InputAdjustmentMath.MinVibrationScale,
                    InputAdjustmentMath.MaxVibrationScale,
                    nameof(value)
                );
                if (clamped == _vibrationScale)
                    return;

                _vibrationScale = clamped;
                if (_vibrationScale <= 0f)
                    _service.Devices.StopHaptics();
                MarkDirtyAndNotify();
            }
        }

        public bool HasUnsavedChanges => _hasUnsavedChanges;

        public event Action? Changed;

        public AimContextSettings GetAimContext(string name)
        {
            _service.ThrowIfDisposed();
            ValidateContextName(name);

            if (!_aimContexts.TryGetValue(name, out var settings))
                throw new KeyNotFoundException($"エイムコンテキスト '{name}' は登録されていません。");

            return settings;
        }

        public bool TryGetAimContext(string name, out AimContextSettings settings)
        {
            _service.ThrowIfDisposed();
            if (string.IsNullOrWhiteSpace(name))
            {
                settings = default;
                return false;
            }

            return _aimContexts.TryGetValue(name, out settings);
        }

        public void SetAimContext(string name, AimContextSettings settings)
        {
            _service.ThrowIfDisposed();
            ValidateContextName(name);

            var normalized = settings.Normalized();
            if (_aimContexts.TryGetValue(name, out var existing) && existing == normalized)
                return;

            _aimContexts[name] = normalized;
            MarkDirtyAndNotify();
        }

        public bool RemoveAimContext(string name)
        {
            _service.ThrowIfDisposed();
            if (string.IsNullOrWhiteSpace(name))
                return false;

            if (!_aimContexts.Remove(name))
                return false;

            MarkDirtyAndNotify();
            return true;
        }

        public void ClearAimContexts()
        {
            _service.ThrowIfDisposed();
            if (_aimContexts.Count == 0)
                return;

            _aimContexts.Clear();
            MarkDirtyAndNotify();
        }

        public void SetActiveAimContext(string? name)
        {
            _service.ThrowIfDisposed();
            if (name is not null && string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("エイムコンテキスト名が空または空白のみです。", nameof(name));

            var previous = ActiveAimContext;
            _baseAimContext = name;
            var current = ActiveAimContext;
            if (!string.Equals(previous, current, StringComparison.Ordinal))
                Changed?.Invoke();
        }

        public IDisposable PushAimContext(string name)
        {
            _service.ThrowIfDisposed();
            ValidateContextName(name);

            var previous = ActiveAimContext;
            var scope = new AimContextScope(this, name);
            _aimContextStack.Add(scope);
            var current = ActiveAimContext;
            if (!string.Equals(previous, current, StringComparison.Ordinal))
                Changed?.Invoke();

            return scope;
        }

        public InputAdjustmentRole GetRole(InputAction action)
        {
            _service.ThrowIfDisposed();
            var state = _service.GetOrCreateActionState(action);
            return state.Role;
        }

        public void SetRole(InputAction action, InputAdjustmentRole role)
        {
            _service.ThrowIfDisposed();
            var state = _service.GetOrCreateActionState(action);
            var hasExplicitRole = role != InputAdjustmentRole.None;
            if (state.Role == role && state.HasExplicitRole == hasExplicitRole)
                return;

            state.Role = role;
            state.HasExplicitRole = hasExplicitRole;
            state.ResetTransientState();
            if (role == InputAdjustmentRole.Look || role == InputAdjustmentRole.Move)
                WarnIfGlobalDeadzoneConflicts();
            Changed?.Invoke();
        }

        public ButtonActivationMode GetButtonMode(InputAction action)
        {
            _service.ThrowIfDisposed();
            _service.ValidateActionBelongsToAsset(action);
            var key = BuildActionKey(action.actionMap!.name, action.name);
            return _buttonModes.TryGetValue(key, out var mode) ? mode : ButtonActivationMode.Hold;
        }

        public ButtonActivationMode GetButtonMode(string mapName, string actionName)
        {
            _service.ThrowIfDisposed();
            var action = _service.ResolveActionInternal(mapName, actionName);
            var key = BuildActionKey(action.actionMap!.name, action.name);
            return _buttonModes.TryGetValue(key, out var mode) ? mode : ButtonActivationMode.Hold;
        }

        public void SetButtonMode(InputAction action, ButtonActivationMode mode)
        {
            _service.ThrowIfDisposed();
            ValidateButtonMode(mode);
            var state = _service.GetOrCreateActionState(action);
            ApplyButtonMode(action, state, mode);
        }

        public void SetButtonMode(string mapName, string actionName, ButtonActivationMode mode)
        {
            _service.ThrowIfDisposed();
            ValidateButtonMode(mode);
            var action = _service.ResolveActionInternal(mapName, actionName);
            var state = _service.GetOrCreateActionState(action);
            ApplyButtonMode(action, state, mode);
        }

        public void Load()
        {
            _service.ThrowIfDisposed();

            var snapshot = _store?.Load();
            if (snapshot is null)
                return;

            ApplySnapshotInternal(snapshot, markUnsaved: false);
            Changed?.Invoke();
        }

        public void Save()
        {
            _service.ThrowIfDisposed();

            _store?.Save(ExportSnapshot());
            _hasUnsavedChanges = false;
        }

        public void ResetDefaults(bool clearStore = false)
        {
            _service.ThrowIfDisposed();

            _lookStick = StickSettings.LookDefault;
            _moveStick = StickSettings.MoveDefault;
            _mouseLook = PointerSettings.Default;
            _leftTrigger = TriggerSettings.Default;
            _rightTrigger = TriggerSettings.Default;
            _globalAdsMultiplier = AimContextSettings.DefaultSensitivityMultiplier;
            _usePerContextAimMultipliers = false;
            _vibrationEnabled = true;
            _vibrationScale = DefaultVibrationScale;
            _aimContexts.Clear();
            _buttonModes.Clear();

            SyncAllActionButtonModes();

            if (clearStore)
                _store?.Clear();

            _hasUnsavedChanges = !clearStore;
            Changed?.Invoke();
        }

        public InputAdjustmentSnapshot ExportSnapshot()
        {
            _service.ThrowIfDisposed();

            return new InputAdjustmentSnapshot
            {
                LookStick = _lookStick,
                MoveStick = _moveStick,
                MouseLook = _mouseLook,
                LeftTrigger = _leftTrigger,
                RightTrigger = _rightTrigger,
                GlobalAdsMultiplier = _globalAdsMultiplier,
                UsePerContextAimMultipliers = _usePerContextAimMultipliers,
                AimContexts = new Dictionary<string, AimContextSettings>(_aimContexts, StringComparer.Ordinal),
                ButtonModes = new Dictionary<string, ButtonActivationMode>(_buttonModes, StringComparer.Ordinal),
                VibrationEnabled = _vibrationEnabled,
                VibrationScale = _vibrationScale,
            };
        }

        public void ApplySnapshot(InputAdjustmentSnapshot snapshot)
        {
            _service.ThrowIfDisposed();
            if (snapshot is null)
                throw new ArgumentNullException(nameof(snapshot));

            ApplySnapshotInternal(snapshot, markUnsaved: true);
            if (!_vibrationEnabled || _vibrationScale <= 0f)
                _service.Devices.StopHaptics();
            Changed?.Invoke();
        }

        internal Vector2 ApplyVector2(ActionState state, Vector2 raw, InputControl? activeControl)
        {
            var role = state.Role;
            if (role == InputAdjustmentRole.None)
                return raw;

            var device = ResolveDevice(activeControl);
            if (OnScreenDevicePool.IsOnScreenDevice(device))
                return raw;

            if (role == InputAdjustmentRole.Look)
            {
                ResolveAimModifiers(out var aimMultiplier, out var responseCurveOverride);
                if (device is Mouse or Pointer)
                    return _mouseLook.Apply(raw, aimMultiplier);

                return _lookStick.Apply(raw, aimMultiplier, responseCurveOverride, state.OuterBoostFactor);
            }

            if (role == InputAdjustmentRole.Move)
                return _moveStick.Apply(raw, outerBoostFactor: state.OuterBoostFactor);

            return raw;
        }

        internal float ApplyFloat(ActionState state, float raw, InputControl? activeControl)
        {
            var role = state.Role;
            if (role == InputAdjustmentRole.None)
                return raw;

            var device = ResolveDevice(activeControl);
            if (OnScreenDevicePool.IsOnScreenDevice(device))
                return raw;

            if (role == InputAdjustmentRole.LeftTrigger)
                return _leftTrigger.Apply(raw);

            if (role == InputAdjustmentRole.RightTrigger)
                return _rightTrigger.Apply(raw);

            return raw;
        }

        internal void ResetAllToggles()
        {
            var states = _service.TrackedActionStates;
            for (var i = 0; i < states.Count; i++)
            {
                states[i].ResetToggle();
            }
        }

        internal void DisposeInternal()
        {
            if (_disposed)
                return;

            _disposed = true;
            InputSystem.onAfterUpdate -= _onAfterUpdate;
            _aimContextStack.Clear();
            _baseAimContext = null;
            _aimContexts.Clear();
            _buttonModes.Clear();
            Changed = null;
        }

        private void OnAfterUpdate()
        {
            if (_disposed || _service.IsDisposed)
                return;

            var currentStep = _service.CurrentUpdateStep;
            var currentTime = TimeProvider?.Invoke() ?? InputState.currentTime;
            var states = _service.TrackedActionStates;
            for (var i = 0; i < states.Count; i++)
            {
                UpdateActionState(states[i], currentStep, currentTime);
            }
        }

        private void UpdateActionState(ActionState state, uint currentStep, double currentTime)
        {
            var action = state.Action;
            if (!action.enabled)
            {
                state.TriggerPressed = false;
                state.PreviousLogicalPressed = false;
                state.OuterBoostElapsedSeconds = 0f;
                state.OuterBoostFactor = NoOuterBoostFactor;
                state.LastStepTime = currentTime;
                return;
            }

            var role = state.Role;
            if (role == InputAdjustmentRole.Look || role == InputAdjustmentRole.Move)
                UpdateOuterBoost(state, role, currentTime);

            var logicalPressed = UpdateTriggerStateAndGetLogicalPressed(state, role, currentStep);

            if (state.ButtonMode == ButtonActivationMode.Toggle)
            {
                if (logicalPressed && !state.PreviousLogicalPressed)
                    state.ToggleActive = !state.ToggleActive;
            }

            state.PreviousLogicalPressed = logicalPressed;
        }

        private void UpdateOuterBoost(ActionState state, InputAdjustmentRole role, double currentTime)
        {
            var stick = role == InputAdjustmentRole.Look ? _lookStick : _moveStick;
            var outerBoost = stick.OuterBoost;
            if (!outerBoost.IsEnabled)
            {
                state.OuterBoostElapsedSeconds = 0f;
                state.OuterBoostFactor = NoOuterBoostFactor;
                state.LastStepTime = currentTime;
                return;
            }

            var device = ResolveDevice(state.Action.activeControl);
            if (
                OnScreenDevicePool.IsOnScreenDevice(device)
                || (role == InputAdjustmentRole.Look && device is Mouse or Pointer)
            )
            {
                state.OuterBoostElapsedSeconds = 0f;
                state.OuterBoostFactor = NoOuterBoostFactor;
                state.LastStepTime = currentTime;
                return;
            }

            if (!TryReadVector2(state.Action, out var raw))
            {
                state.OuterBoostElapsedSeconds = 0f;
                state.OuterBoostFactor = NoOuterBoostFactor;
                state.LastStepTime = currentTime;
                return;
            }

            if (InputAdjustmentMath.IsAtOuterThreshold(raw.x, raw.y, stick.OuterDeadzone, stick.DeadzoneShape))
            {
                var deltaSeconds = double.IsNaN(state.LastStepTime)
                    ? 0.0
                    : Math.Max(0.0, currentTime - state.LastStepTime);
                state.OuterBoostElapsedSeconds += (float)deltaSeconds;
                state.OuterBoostFactor = InputAdjustmentMath.ComputeOuterBoostFactor(
                    state.OuterBoostElapsedSeconds,
                    outerBoost.RampUpDelaySeconds,
                    outerBoost.RampUpDurationSeconds
                );
            }
            else
            {
                state.OuterBoostElapsedSeconds = 0f;
                state.OuterBoostFactor = NoOuterBoostFactor;
            }

            state.LastStepTime = currentTime;
        }

        private bool UpdateTriggerStateAndGetLogicalPressed(
            ActionState state,
            InputAdjustmentRole role,
            uint currentStep
        )
        {
            if (role == InputAdjustmentRole.LeftTrigger || role == InputAdjustmentRole.RightTrigger)
            {
                var triggerSettings = role == InputAdjustmentRole.LeftTrigger ? _leftTrigger : _rightTrigger;
                var raw = TryReadFloat(state.Action, out var value) ? value : 0f;
                var adjusted = ApplyFloat(state, raw, state.Action.activeControl);
                var pressedNow = adjusted >= triggerSettings.PressThreshold;

                if (pressedNow && !state.TriggerPressed)
                    state.TriggerPressedAtStep = currentStep;
                else if (!pressedNow && state.TriggerPressed)
                    state.TriggerReleasedAtStep = currentStep;

                state.TriggerPressed = pressedNow;
                return pressedNow;
            }

            return state.Action.IsPressed();
        }

        private void ApplySnapshotInternal(InputAdjustmentSnapshot snapshot, bool markUnsaved)
        {
            var lookStick = snapshot.LookStick.Normalized();
            var moveStick = snapshot.MoveStick.Normalized();
            var mouseLook = snapshot.MouseLook.Normalized();
            var leftTrigger = snapshot.LeftTrigger.Normalized();
            var rightTrigger = snapshot.RightTrigger.Normalized();
            var globalAdsMultiplier = InputAdjustmentMath.ValidateAndClamp(
                snapshot.GlobalAdsMultiplier,
                InputAdjustmentMath.MinAimMultiplier,
                InputAdjustmentMath.MaxAimMultiplier,
                nameof(snapshot.GlobalAdsMultiplier)
            );
            var vibrationScale = InputAdjustmentMath.ValidateAndClamp(
                snapshot.VibrationScale,
                InputAdjustmentMath.MinVibrationScale,
                InputAdjustmentMath.MaxVibrationScale,
                nameof(snapshot.VibrationScale)
            );

            var normalizedAimContexts = new Dictionary<string, AimContextSettings>(StringComparer.Ordinal);
            if (snapshot.AimContexts is not null)
            {
                foreach (var pair in snapshot.AimContexts)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key))
                        continue;

                    normalizedAimContexts[pair.Key] = pair.Value.Normalized();
                }
            }

            var normalizedButtonModes = new Dictionary<string, ButtonActivationMode>(StringComparer.Ordinal);
            if (snapshot.ButtonModes is not null)
            {
                foreach (var pair in snapshot.ButtonModes)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key))
                        continue;

                    ValidateButtonMode(pair.Value);
                    if (pair.Value != ButtonActivationMode.Hold)
                        normalizedButtonModes[pair.Key] = pair.Value;
                }
            }

            _lookStick = lookStick;
            _moveStick = moveStick;
            _mouseLook = mouseLook;
            _leftTrigger = leftTrigger;
            _rightTrigger = rightTrigger;
            _globalAdsMultiplier = globalAdsMultiplier;
            _usePerContextAimMultipliers = snapshot.UsePerContextAimMultipliers;
            _vibrationEnabled = snapshot.VibrationEnabled;
            _vibrationScale = vibrationScale;

            _aimContexts.Clear();
            foreach (var pair in normalizedAimContexts)
                _aimContexts[pair.Key] = pair.Value;

            _buttonModes.Clear();
            foreach (var pair in normalizedButtonModes)
                _buttonModes[pair.Key] = pair.Value;

            SyncAllActionButtonModes();
            _hasUnsavedChanges = markUnsaved;
        }

        private void ApplyButtonMode(InputAction action, ActionState state, ButtonActivationMode mode)
        {
            var key = BuildActionKey(action.actionMap!.name, action.name);
            var existing = _buttonModes.TryGetValue(key, out var savedMode) ? savedMode : ButtonActivationMode.Hold;
            if (existing == mode && state.ButtonMode == mode)
                return;

            if (mode == ButtonActivationMode.Hold)
            {
                _buttonModes.Remove(key);
                state.ButtonMode = ButtonActivationMode.Hold;
                state.ResetToggle();
            }
            else
            {
                _buttonModes[key] = mode;
                state.ButtonMode = mode;
            }

            MarkDirtyAndNotify();
        }

        private void SyncAllActionButtonModes()
        {
            var tracked = _service.TrackedActionStates;
            for (var i = 0; i < tracked.Count; i++)
            {
                var state = tracked[i];
                var action = state.Action;
                var map = action.actionMap;
                var mode =
                    map is not null && _buttonModes.TryGetValue(BuildActionKey(map.name, action.name), out var saved)
                        ? saved
                        : ButtonActivationMode.Hold;

                state.ButtonMode = mode;
                if (mode == ButtonActivationMode.Hold)
                    state.ResetToggle();
            }

            foreach (var pair in _buttonModes)
            {
                if (!TryFindActionByKey(pair.Key, out var action))
                    continue;

                var state = _service.GetOrCreateActionState(action);
                state.ButtonMode = pair.Value;
            }
        }

        private bool TryFindActionByKey(string key, out InputAction action)
        {
            var separatorIndex = key.IndexOf(ActionKeySeparator, StringComparison.Ordinal);
            if (separatorIndex <= 0 || separatorIndex >= key.Length - 1)
            {
                action = null!;
                return false;
            }

            var mapName = key.Substring(0, separatorIndex);
            var actionName = key.Substring(separatorIndex + 1);
            var map = _asset.FindActionMap(mapName, throwIfNotFound: false);
            if (map is null)
            {
                action = null!;
                return false;
            }

            var found = map.FindAction(actionName, throwIfNotFound: false);
            if (found is null)
            {
                action = null!;
                return false;
            }

            action = found;
            return true;
        }

        private void ResolveAimModifiers(out float aimMultiplier, out float? responseCurveOverride)
        {
            var activeContext = ActiveAimContext;
            if (activeContext is null)
            {
                aimMultiplier = AimContextSettings.DefaultSensitivityMultiplier;
                responseCurveOverride = null;
                return;
            }

            if (_aimContexts.TryGetValue(activeContext, out var settings))
            {
                aimMultiplier = _usePerContextAimMultipliers ? settings.SensitivityMultiplier : _globalAdsMultiplier;
                responseCurveOverride = settings.StickResponseCurveOverride;
                return;
            }

            aimMultiplier = _globalAdsMultiplier;
            responseCurveOverride = null;
        }

        private InputDevice? ResolveDevice(InputControl? activeControl) =>
            activeControl?.device ?? _service.Devices.ActiveDevice;

        private void PopAimContext(AimContextScope scope)
        {
            if (_disposed)
                return;

            var previous = ActiveAimContext;
            for (var i = _aimContextStack.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_aimContextStack[i], scope))
                {
                    _aimContextStack.RemoveAt(i);
                    var current = ActiveAimContext;
                    if (!string.Equals(previous, current, StringComparison.Ordinal))
                        Changed?.Invoke();
                    return;
                }
            }
        }

        private void MarkDirtyAndNotify()
        {
            _hasUnsavedChanges = true;
            Changed?.Invoke();
        }

        private void WarnIfGlobalDeadzoneConflicts()
        {
            if (_hasWarnedGlobalDeadzoneConflict)
                return;

            var settings = InputSystem.settings;
            if (settings == null)
                return;

            if (
                settings.defaultDeadzoneMin > _lookStick.InnerDeadzone
                || settings.defaultDeadzoneMin > _moveStick.InnerDeadzone
                || settings.defaultDeadzoneMax < _lookStick.OuterDeadzone
                || settings.defaultDeadzoneMax < _moveStick.OuterDeadzone
            )
            {
                _hasWarnedGlobalDeadzoneConflict = true;
                _globalDeadzoneConflictMessage(_logger, settings.defaultDeadzoneMin, settings.defaultDeadzoneMax, null);
            }
        }

        private static bool TryReadVector2(InputAction action, out Vector2 value)
        {
            var valueType = action.activeValueType;
            if (valueType is not null && valueType != typeof(Vector2))
            {
                value = default;
                return false;
            }

            try
            {
                value = action.ReadValue<Vector2>();
                return true;
            }
            catch (InvalidOperationException)
            {
                value = default;
                return false;
            }
        }

        private static bool TryReadFloat(InputAction action, out float value)
        {
            var valueType = action.activeValueType;
            if (valueType is not null && valueType != typeof(float))
            {
                value = 0f;
                return false;
            }

            try
            {
                value = action.ReadValue<float>();
                return true;
            }
            catch (InvalidOperationException)
            {
                value = 0f;
                return false;
            }
        }

        private static string BuildActionKey(string mapName, string actionName) =>
            string.Concat(mapName, ActionKeySeparator, actionName);

        private static void ValidateContextName(string name)
        {
            if (name is null)
                throw new ArgumentNullException(nameof(name));
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("エイムコンテキスト名が空または空白のみです。", nameof(name));
        }

        private static void ValidateButtonMode(ButtonActivationMode mode)
        {
            if (mode != ButtonActivationMode.Hold && mode != ButtonActivationMode.Toggle)
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "未対応のボタン動作モードです。");
        }

        private sealed class AimContextScope : IDisposable
        {
            private InputAdjustments? _owner;

            internal AimContextScope(InputAdjustments owner, string name)
            {
                _owner = owner;
                Name = name;
            }

            internal string Name { get; }

            public void Dispose()
            {
                var owner = Interlocked.Exchange(ref _owner, null);
                owner?.PopAimContext(this);
            }
        }
    }
}
