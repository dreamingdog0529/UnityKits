using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public sealed class InputDevices
    {
        private readonly InputService _service;

        internal InputDevices(
            InputService service,
            InputActionAsset asset,
            InputServiceConfig config,
            ILogger<InputService> logger
        )
        {
            _service = service;
            Mode = config.DeviceMode;
            _ = asset;
            _ = logger;
        }

        internal InputService Service => _service;

        public InputDeviceMode Mode { get; private set; }

        public IReadOnlyList<InputDevice> AssignedDevices => Array.Empty<InputDevice>();

        public IReadOnlyList<InputDevice> LostDevices => Array.Empty<InputDevice>();

        public bool HasLostDevice => false;

        public InputDevice? ActiveDevice => null;

        public InputDeviceFamily ActiveDeviceFamily => InputDeviceFamily.Unknown;

        public string? ActiveControlScheme => null;

        public event Action? AssignedDevicesChanged
        {
            add { }
            remove { }
        }

        public event Action? ActiveDeviceChanged
        {
            add { }
            remove { }
        }

        public event Action<InputDevice>? DeviceLost
        {
            add { }
            remove { }
        }

        public event Action<InputDevice>? DeviceRegained
        {
            add { }
            remove { }
        }

        public void PairDevice(InputDevice device) => throw new NotImplementedException();

        public void PairDevices(ReadOnlySpan<InputDevice> devices) => throw new NotImplementedException();

        public void UnpairDevice(InputDevice device) => throw new NotImplementedException();

        public void UnpairAllDevices() => throw new NotImplementedException();

        public void UseAnyDevice() => throw new NotImplementedException();

        public void SetMotorSpeeds(float lowFrequency, float highFrequency) => throw new NotImplementedException();

        public void StopHaptics() { }

        internal bool IsDeviceAllowedForRebind(InputDevice device) => true;

        internal void OnSuppressedChanged(bool suppressed)
        {
            if (suppressed)
                StopHaptics();
        }

        internal void DisposeInternal() { }
    }
}
