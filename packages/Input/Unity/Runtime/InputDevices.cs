using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Haptics;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Users;
using UnityEngine.InputSystem.Utilities;

namespace UnityKits.Input
{
    public sealed class InputDevices
    {
        private const float MinMotorSpeed = 0f;
        private const float MaxMotorSpeed = 1f;
        private const int DefaultDeviceCapacity = 2;

        private static readonly Action<Microsoft.Extensions.Logging.ILogger, string, Exception?> _hapticsFailedMessage =
            LoggerMessage.Define<string>(
                LogLevel.Warning,
                new EventId(101, "HapticsFailed"),
                "デバイス '{DeviceName}' へのハプティクス送出に失敗したため無視しました"
            );

        private readonly InputService _service;
        private readonly InputActionAsset _asset;
        private readonly ILogger<InputService> _logger;
        private readonly IInputDeviceFamilyResolver _resolver;
        private readonly bool _isSessionManaged;
        private readonly float _stickThreshold;
        private readonly float _stickThresholdSqr;
        private readonly float _pointerPixels;
        private readonly float _cooldownSeconds;
        private readonly List<InputDevice> _assignedDevices = new(DefaultDeviceCapacity);
        private readonly ReadOnlyCollection<InputDevice> _assignedDevicesView;
        private readonly List<InputDevice> _lostDevices = new(DefaultDeviceCapacity);
        private readonly ReadOnlyCollection<InputDevice> _lostDevicesView;
        private readonly List<InputDevice> _activeRumbleDevices = new(DefaultDeviceCapacity);
        private readonly Action<InputEventPtr, InputDevice> _onInputEvent;
        private readonly Action<InputUser, InputUserChange, InputDevice?> _onUserChange;
        private readonly Action<bool> _onApplicationFocusChanged;

        private InputUser _user;
        private bool _hasUser;
        private bool _userChangeHooked;
        private InputDevice? _activeDevice;
        private int _activeDeviceId = InputDevice.InvalidDeviceId;
        private InputDeviceFamily _activeDeviceFamily = InputDeviceFamily.Unknown;
        private string? _activeControlScheme;
        private double _lastSwitchTime = double.NegativeInfinity;
        private int _pendingPointerDeviceId = InputDevice.InvalidDeviceId;
        private float _pendingPointerDistance;
        private bool _disposed;

        internal InputDevices(
            InputService service,
            InputActionAsset asset,
            InputServiceConfig config,
            ILogger<InputService> logger
        )
        {
            _service = service;
            _asset = asset;
            _logger = logger;
            _resolver = config.DeviceFamilyResolver ?? DefaultInputDeviceFamilyResolver.Instance;
            _isSessionManaged = config.IsSessionManaged;
            _stickThreshold = config.DeviceSwitchStickThreshold;
            _stickThresholdSqr = _stickThreshold * _stickThreshold;
            _pointerPixels = config.DeviceSwitchPointerPixels;
            _cooldownSeconds = config.DeviceSwitchCooldownSeconds;

            _assignedDevicesView = new ReadOnlyCollection<InputDevice>(_assignedDevices);
            _lostDevicesView = new ReadOnlyCollection<InputDevice>(_lostDevices);
            _onInputEvent = OnInputEvent;
            _onUserChange = OnUserChange;
            _onApplicationFocusChanged = OnApplicationFocusChanged;

            Mode = config.DeviceMode;

            InputSystem.onEvent += _onInputEvent;
            Application.focusChanged += _onApplicationFocusChanged;

            try
            {
                var initialDevices = config.InitialDevices;
                var hasInitialDevices = initialDevices is not null && initialDevices.Count > 0;
                if (Mode == InputDeviceMode.Assigned || hasInitialDevices)
                {
                    Mode = InputDeviceMode.Assigned;
                    EnsureAssignedUser();

                    if (hasInitialDevices)
                    {
                        for (var i = 0; i < initialDevices!.Count; i++)
                        {
                            var device = initialDevices[i];
                            if (device is null)
                                continue;

                            if (!ContainsDevice(_assignedDevices, device))
                            {
                                _assignedDevices.Add(device);
                                InputUser.PerformPairingWithDevice(device, _user);
                            }
                        }
                    }

                    SyncAssetDevices();
                    if (_assignedDevices.Count > 0)
                        SetActiveDevice(_assignedDevices[0], updateSwitchTime: false, switchTime: 0d);
                }
            }
            catch
            {
                DisposeInternal();
                throw;
            }
        }

        internal InputService Service => _service;

        public InputDeviceMode Mode { get; private set; }

        public IReadOnlyList<InputDevice> AssignedDevices => _assignedDevicesView;

        public IReadOnlyList<InputDevice> LostDevices => _lostDevicesView;

        public bool HasLostDevice => _lostDevices.Count > 0;

        public InputDevice? ActiveDevice => _activeDevice;

        public InputDeviceFamily ActiveDeviceFamily => _activeDeviceFamily;

        public string? ActiveControlScheme => _activeControlScheme;

        public event Action? AssignedDevicesChanged;

        public event Action? ActiveDeviceChanged;

        public event Action<InputDevice>? DeviceLost;

        public event Action<InputDevice>? DeviceRegained;

        public void PairDevice(InputDevice device)
        {
            _service.ThrowIfDisposed();
            ThrowIfSessionManaged();
            PairDeviceInternal(device);
        }

        public void PairDevices(ReadOnlySpan<InputDevice> devices)
        {
            _service.ThrowIfDisposed();
            ThrowIfSessionManaged();
            PairDevicesInternal(devices);
        }

        public void UnpairDevice(InputDevice device)
        {
            _service.ThrowIfDisposed();
            ThrowIfSessionManaged();
            UnpairDeviceInternal(device);
        }

        public void UnpairAllDevices()
        {
            _service.ThrowIfDisposed();
            ThrowIfSessionManaged();
            UnpairAllDevicesInternal();
        }

        public void UseAnyDevice()
        {
            _service.ThrowIfDisposed();
            ThrowIfSessionManaged();
            UseAnyDeviceInternal();
        }

        public void SetMotorSpeeds(float lowFrequency, float highFrequency)
        {
            _service.ThrowIfDisposed();

            var low = ClampMotorSpeed(lowFrequency);
            var high = ClampMotorSpeed(highFrequency);

            if (_service.IsSuppressed || !_service.Adjustments.VibrationEnabled)
            {
                low = MinMotorSpeed;
                high = MinMotorSpeed;
            }
            else
            {
                var scale = ClampMotorSpeed(_service.Adjustments.VibrationScale);
                low = ClampMotorSpeed(low * scale);
                high = ClampMotorSpeed(high * scale);
            }

            if (Mode == InputDeviceMode.Assigned)
            {
                for (var i = 0; i < _assignedDevices.Count; i++)
                {
                    ApplyMotorSpeedsToDevice(_assignedDevices[i], low, high);
                }

                return;
            }

            if (_activeDevice is IDualMotorRumble)
            {
                ApplyMotorSpeedsToDevice(_activeDevice, low, high);
                return;
            }

            if (_activeDevice is null && Gamepad.current is not null)
            {
                ApplyMotorSpeedsToDevice(Gamepad.current, low, high);
            }
        }

        public void StopHaptics()
        {
            for (var i = 0; i < _activeRumbleDevices.Count; i++)
            {
                TrySetMotorSpeeds(_activeRumbleDevices[i], MinMotorSpeed, MinMotorSpeed);
            }

            _activeRumbleDevices.Clear();

            for (var i = 0; i < _assignedDevices.Count; i++)
            {
                TrySetMotorSpeeds(_assignedDevices[i], MinMotorSpeed, MinMotorSpeed);
            }
        }

        internal void PairDeviceInternal(InputDevice device)
        {
            if (device is null)
                throw new ArgumentNullException(nameof(device));

            var modeChanged = EnsureAssignedMode();
            var alreadyAssigned = ContainsDevice(_assignedDevices, device);
            var removedLost = RemoveDevice(_lostDevices, device);

            if (!alreadyAssigned)
            {
                _assignedDevices.Add(device);
                InputUser.PerformPairingWithDevice(device, _user);
            }

            SyncAssetDevices();

            if (_activeDevice is null)
                SetActiveDevice(device, updateSwitchTime: false, switchTime: 0d);

            if (modeChanged || !alreadyAssigned || removedLost)
                AssignedDevicesChanged?.Invoke();
        }

        internal void PairDevicesInternal(ReadOnlySpan<InputDevice> devices)
        {
            for (var i = 0; i < devices.Length; i++)
            {
                if (devices[i] is null)
                    throw new ArgumentException("デバイス配列に null を含めることはできません。", nameof(devices));
            }

            var modeChanged = EnsureAssignedMode();
            var changed = modeChanged;

            for (var i = 0; i < devices.Length; i++)
            {
                var device = devices[i];
                if (RemoveDevice(_lostDevices, device))
                    changed = true;

                if (!ContainsDevice(_assignedDevices, device))
                {
                    _assignedDevices.Add(device);
                    InputUser.PerformPairingWithDevice(device, _user);
                    changed = true;
                }
            }

            SyncAssetDevices();

            if (_activeDevice is null && _assignedDevices.Count > 0)
                SetActiveDevice(_assignedDevices[0], updateSwitchTime: false, switchTime: 0d);

            if (changed)
                AssignedDevicesChanged?.Invoke();
        }

        internal void UnpairDeviceInternal(InputDevice device)
        {
            if (device is null)
                throw new ArgumentNullException(nameof(device));

            if (Mode != InputDeviceMode.Assigned)
                return;

            var removedAssigned = RemoveDevice(_assignedDevices, device);
            var removedLost = RemoveDevice(_lostDevices, device);
            if (!removedAssigned && !removedLost)
                return;

            StopHapticsForDevice(device);

            if (_hasUser && _user.valid)
                _user.UnpairDevice(device);

            SyncAssetDevices();

            if (_activeDevice is not null && IsSameDevice(_activeDevice, device))
            {
                SetActiveDevice(
                    _assignedDevices.Count > 0 ? _assignedDevices[0] : null,
                    updateSwitchTime: false,
                    switchTime: 0d
                );
            }

            AssignedDevicesChanged?.Invoke();
        }

        internal void UnpairAllDevicesInternal()
        {
            if (Mode != InputDeviceMode.Assigned)
                return;

            var hadDevices = _assignedDevices.Count > 0 || _lostDevices.Count > 0;
            StopHaptics();
            _assignedDevices.Clear();
            _lostDevices.Clear();

            if (_hasUser && _user.valid)
                _user.UnpairDevices();

            SyncAssetDevices();

            if (_activeDevice is not null)
                SetActiveDevice(null, updateSwitchTime: false, switchTime: 0d);

            if (hadDevices)
                AssignedDevicesChanged?.Invoke();
        }

        internal void ReplaceDevicesInternal(ReadOnlySpan<InputDevice> devices, InputDevice? regainedDevice = null)
        {
            for (var i = 0; i < devices.Length; i++)
            {
                if (devices[i] is null)
                    throw new ArgumentException("デバイス配列に null を含めることはできません。", nameof(devices));
            }

            var hadLostDevices = _lostDevices.Count > 0;
            EnsureAssignedMode();
            StopHaptics();

            _assignedDevices.Clear();
            _lostDevices.Clear();

            if (_hasUser && _user.valid)
                _user.UnpairDevices();

            for (var i = 0; i < devices.Length; i++)
            {
                var device = devices[i];
                if (!ContainsDevice(_assignedDevices, device))
                {
                    _assignedDevices.Add(device);
                    InputUser.PerformPairingWithDevice(device, _user);
                }
            }

            SyncAssetDevices();

            var nextActive = _assignedDevices.Count > 0 ? _assignedDevices[0] : null;
            if (nextActive is null || _activeDevice is null || !ContainsDevice(_assignedDevices, _activeDevice))
                SetActiveDevice(nextActive, updateSwitchTime: false, switchTime: 0d);

            AssignedDevicesChanged?.Invoke();

            if (hadLostDevices && regainedDevice is not null)
                DeviceRegained?.Invoke(regainedDevice);
        }

        internal void UseAnyDeviceInternal()
        {
            if (Mode == InputDeviceMode.AnyDevice)
                return;

            StopHaptics();
            ReleaseAssignedUser();
            _assignedDevices.Clear();
            _lostDevices.Clear();
            Mode = InputDeviceMode.AnyDevice;
            _asset.devices = null;
            AssignedDevicesChanged?.Invoke();
        }

        internal bool ContainsAssignedOrLostDevice(InputDevice device)
        {
            return ContainsDevice(_assignedDevices, device) || ContainsDevice(_lostDevices, device);
        }

        internal bool HasDeviceOfType<TDevice>()
            where TDevice : InputDevice
        {
            for (var i = 0; i < _assignedDevices.Count; i++)
            {
                if (_assignedDevices[i] is TDevice)
                    return true;
            }

            for (var i = 0; i < _lostDevices.Count; i++)
            {
                if (_lostDevices[i] is TDevice)
                    return true;
            }

            return false;
        }

        internal bool IsDeviceAllowedForRebind(InputDevice device)
        {
            if (device is null)
                return false;

            if (Mode == InputDeviceMode.AnyDevice)
                return true;

            return ContainsDeviceById(_assignedDevices, device.deviceId);
        }

        internal void OnSuppressedChanged(bool suppressed)
        {
            if (suppressed && !_disposed)
                StopHaptics();
        }

        internal void DisposeInternal()
        {
            if (_disposed)
                return;

            _disposed = true;
            StopHaptics();

            InputSystem.onEvent -= _onInputEvent;
            Application.focusChanged -= _onApplicationFocusChanged;
            ReleaseAssignedUser();

            _assignedDevices.Clear();
            _lostDevices.Clear();
            _activeRumbleDevices.Clear();
            _activeDevice = null;
            _activeDeviceId = InputDevice.InvalidDeviceId;
            _activeDeviceFamily = InputDeviceFamily.Unknown;
            _activeControlScheme = null;

            AssignedDevicesChanged = null;
            ActiveDeviceChanged = null;
            DeviceLost = null;
            DeviceRegained = null;
        }

        private void ThrowIfSessionManaged()
        {
            if (_isSessionManaged)
            {
                throw new InvalidOperationException(
                    "セッション管理下のサービスではデバイス割り当てを直接変更できません。InputSession 経由で操作してください。"
                );
            }
        }

        private bool EnsureAssignedMode()
        {
            var modeChanged = Mode != InputDeviceMode.Assigned;
            Mode = InputDeviceMode.Assigned;
            EnsureAssignedUser();
            return modeChanged;
        }

        private void EnsureAssignedUser()
        {
            if (!_hasUser || !_user.valid)
            {
                _user = InputUser.CreateUserWithoutPairedDevices();
                _user.AssociateActionsWithUser(_asset);
                _hasUser = true;
            }

            if (!_userChangeHooked)
            {
                InputUser.onChange += _onUserChange;
                _userChangeHooked = true;
            }
        }

        private void ReleaseAssignedUser()
        {
            if (_userChangeHooked)
            {
                InputUser.onChange -= _onUserChange;
                _userChangeHooked = false;
            }

            if (_hasUser)
            {
                var user = _user;
                _hasUser = false;
                _user = default;

                if (user.valid)
                    user.UnpairDevicesAndRemoveUser();
            }
        }

        private void SyncAssetDevices()
        {
            if (_disposed || Mode != InputDeviceMode.Assigned)
                return;

            // InputUser はペアリング 0 台時に asset.devices を null に戻すため、全デバイス受付へのフォールバックを防ぐ
            if (_assignedDevices.Count == 0)
            {
                _asset.devices = Array.Empty<InputDevice>();
                return;
            }

            _asset.devices = new ReadOnlyArray<InputDevice>(_assignedDevices.ToArray());
        }

        private void OnUserChange(InputUser user, InputUserChange change, InputDevice? device)
        {
            if (_disposed || !_hasUser || user.id != _user.id)
                return;

            if (change == InputUserChange.DeviceLost && device is not null)
            {
                if (ContainsDevice(_lostDevices, device))
                {
                    SyncAssetDevices();
                    return;
                }

                RemoveDevice(_assignedDevices, device);
                _lostDevices.Add(device);

                StopHaptics();
                _service.BounceActiveMapsForDeviceLost();
                _service.ResetAllActionStatesForDeviceLost();
                SyncAssetDevices();

                if (_activeDevice is not null && IsSameDevice(_activeDevice, device))
                {
                    SetActiveDevice(
                        _assignedDevices.Count > 0 ? _assignedDevices[0] : null,
                        updateSwitchTime: false,
                        switchTime: 0d
                    );
                }

                AssignedDevicesChanged?.Invoke();
                DeviceLost?.Invoke(device);
                return;
            }

            if (change == InputUserChange.DeviceRegained && device is not null)
            {
                if (!RemoveDevice(_lostDevices, device))
                {
                    SyncAssetDevices();
                    return;
                }

                if (!ContainsDevice(_assignedDevices, device))
                    _assignedDevices.Add(device);

                SyncAssetDevices();

                if (_activeDevice is null)
                    SetActiveDevice(device, updateSwitchTime: false, switchTime: 0d);

                AssignedDevicesChanged?.Invoke();
                DeviceRegained?.Invoke(device);
                return;
            }

            if (change == InputUserChange.DeviceUnpaired || change == InputUserChange.DevicePaired)
            {
                SyncAssetDevices();
            }
        }

        private void OnInputEvent(InputEventPtr eventPtr, InputDevice device)
        {
            if (_disposed || !eventPtr.valid || device is null)
                return;

            var eventType = eventPtr.type;
            if (eventType != StateEvent.Type && eventType != DeltaStateEvent.Type)
                return;

            if (device.deviceId == _activeDeviceId)
                return;

            if (Mode == InputDeviceMode.Assigned && !ContainsDeviceById(_assignedDevices, device.deviceId))
                return;

            var eventTime = eventPtr.time > 0d ? eventPtr.time : InputState.currentTime;
            if (_activeDevice is not null && _cooldownSeconds > 0f && (eventTime - _lastSwitchTime) < _cooldownSeconds)
                return;

            if (!HasSignificantInput(device, eventPtr))
                return;

            SetActiveDevice(device, updateSwitchTime: true, switchTime: eventTime);
        }

        private bool HasSignificantInput(InputDevice device, InputEventPtr eventPtr)
        {
            var allControls = device.allControls;
            for (var i = 0; i < allControls.Count; i++)
            {
                var control = allControls[i];
                if (control.noisy || control.synthetic)
                    continue;

                if (!control.HasValueChangeInEvent(eventPtr))
                    continue;

                if (control is StickControl stick)
                {
                    if (
                        stick.ReadValueFromEvent(eventPtr, out var stickValue)
                        && stickValue.sqrMagnitude >= _stickThresholdSqr
                    )
                        return true;

                    continue;
                }

                if (control is ButtonControl button)
                {
                    if (
                        button.ReadValueFromEvent(eventPtr, out var buttonValue)
                        && buttonValue >= button.pressPointOrDefault
                    )
                        return true;

                    continue;
                }

                if (control is Vector2Control vector2)
                {
                    if (device is Pointer pointer)
                    {
                        if (ReferenceEquals(vector2, pointer.delta))
                        {
                            if (vector2.ReadValueFromEvent(eventPtr, out var delta) && delta.sqrMagnitude > 0f)
                            {
                                if (AccumulatePointerDistance(device.deviceId, Mathf.Sqrt(delta.sqrMagnitude)))
                                    return true;
                            }

                            continue;
                        }

                        if (ReferenceEquals(vector2, pointer.position))
                        {
                            if (vector2.ReadValueFromEvent(eventPtr, out var position))
                            {
                                var diff = position - pointer.position.ReadValue();
                                if (
                                    diff.sqrMagnitude > 0f
                                    && AccumulatePointerDistance(device.deviceId, Mathf.Sqrt(diff.sqrMagnitude))
                                )
                                    return true;
                            }

                            continue;
                        }
                    }

                    if (
                        vector2.ReadValueFromEvent(eventPtr, out var vecValue)
                        && vecValue.sqrMagnitude >= _stickThresholdSqr
                    )
                    {
                        return true;
                    }

                    continue;
                }

                if (control is AxisControl axis)
                {
                    if (control.parent is StickControl)
                        continue;

                    if (device is Pointer && control.parent is Vector2Control)
                        continue;

                    if (axis.ReadValueFromEvent(eventPtr, out var axisValue) && Mathf.Abs(axisValue) >= _stickThreshold)
                        return true;
                }
            }

            return false;
        }

        private bool AccumulatePointerDistance(int deviceId, float distance)
        {
            if (_pendingPointerDeviceId != deviceId)
            {
                _pendingPointerDeviceId = deviceId;
                _pendingPointerDistance = 0f;
            }

            _pendingPointerDistance += distance;
            if (_pendingPointerDistance < _pointerPixels)
                return false;

            _pendingPointerDistance = 0f;
            return true;
        }

        private void SetActiveDevice(InputDevice? device, bool updateSwitchTime, double switchTime)
        {
            _pendingPointerDeviceId = InputDevice.InvalidDeviceId;
            _pendingPointerDistance = 0f;
            var nextId = device?.deviceId ?? InputDevice.InvalidDeviceId;
            var nextFamily = device is null ? InputDeviceFamily.Unknown : _resolver.Resolve(device);
            var nextScheme = ResolveControlScheme(device);

            var changed =
                !ReferenceEquals(_activeDevice, device)
                || _activeDeviceId != nextId
                || _activeDeviceFamily != nextFamily
                || !string.Equals(_activeControlScheme, nextScheme, StringComparison.Ordinal);

            _activeDevice = device;
            _activeDeviceId = nextId;
            _activeDeviceFamily = nextFamily;
            _activeControlScheme = nextScheme;

            if (updateSwitchTime)
                _lastSwitchTime = switchTime;

            if (changed)
                ActiveDeviceChanged?.Invoke();
        }

        private string? ResolveControlScheme(InputDevice? device)
        {
            if (device is null)
                return null;

            var schemes = _asset.controlSchemes;
            for (var i = 0; i < schemes.Count; i++)
            {
                if (schemes[i].SupportsDevice(device))
                    return schemes[i].name;
            }

            return null;
        }

        private void ApplyMotorSpeedsToDevice(InputDevice device, float low, float high)
        {
            if (device is not IDualMotorRumble || !device.added)
                return;

            TrySetMotorSpeeds(device, low, high);

            if (low > MinMotorSpeed || high > MinMotorSpeed)
            {
                if (!ContainsDevice(_activeRumbleDevices, device))
                    _activeRumbleDevices.Add(device);
            }
            else
            {
                RemoveDevice(_activeRumbleDevices, device);
            }
        }

        private void StopHapticsForDevice(InputDevice device)
        {
            RemoveDevice(_activeRumbleDevices, device);
            TrySetMotorSpeeds(device, MinMotorSpeed, MinMotorSpeed);
        }

        private void TrySetMotorSpeeds(InputDevice device, float low, float high)
        {
            if (device is not IDualMotorRumble rumble || !device.added)
                return;

            try
            {
                rumble.SetMotorSpeeds(low, high);
            }
            catch (Exception ex)
            {
                _hapticsFailedMessage(_logger, device.name, ex);
            }
        }

        private void OnApplicationFocusChanged(bool hasFocus)
        {
            if (!hasFocus && !_disposed)
                StopHaptics();
        }

        private static float ClampMotorSpeed(float value)
        {
            if (float.IsNaN(value))
                return MinMotorSpeed;

            if (value <= MinMotorSpeed)
                return MinMotorSpeed;

            if (value >= MaxMotorSpeed)
                return MaxMotorSpeed;

            return value;
        }

        private static bool IsSameDevice(InputDevice left, InputDevice right)
        {
            return ReferenceEquals(left, right) || left.deviceId == right.deviceId;
        }

        private static bool ContainsDevice(List<InputDevice> list, InputDevice target)
        {
            var targetId = target.deviceId;
            for (var i = 0; i < list.Count; i++)
            {
                var current = list[i];
                if (ReferenceEquals(current, target) || current.deviceId == targetId)
                    return true;
            }

            return false;
        }

        private static bool ContainsDeviceById(List<InputDevice> list, int deviceId)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].deviceId == deviceId)
                    return true;
            }

            return false;
        }

        private static bool RemoveDevice(List<InputDevice> list, InputDevice target)
        {
            var targetId = target.deviceId;
            for (var i = list.Count - 1; i >= 0; i--)
            {
                var current = list[i];
                if (ReferenceEquals(current, target) || current.deviceId == targetId)
                {
                    list.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }
    }
}
