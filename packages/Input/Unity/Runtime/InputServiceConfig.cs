using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    internal sealed class InputServiceConfig
    {
        internal const float DefaultDeviceSwitchThreshold = 0.25f;
        internal const float DefaultPointerSwitchDistancePixels = 12f;
        internal const float DefaultDeviceSwitchCooldownSeconds = 0.15f;

        internal IInputBindingStore? BindingStore { get; set; }

        internal IInputAdjustmentStore? AdjustmentStore { get; set; }

        internal bool OwnsAsset { get; set; }

        internal InputDeviceMode DeviceMode { get; set; } = InputDeviceMode.AnyDevice;

        internal IReadOnlyList<InputDevice>? InitialDevices { get; set; }

        internal IInputDeviceFamilyResolver? DeviceFamilyResolver { get; set; }

        internal IInputHintFormatter? HintFormatter { get; set; }

        internal float DeviceSwitchStickThreshold { get; set; } = DefaultDeviceSwitchThreshold;

        internal float DeviceSwitchPointerPixels { get; set; } = DefaultPointerSwitchDistancePixels;

        internal float DeviceSwitchCooldownSeconds { get; set; } = DefaultDeviceSwitchCooldownSeconds;

        internal bool IsSessionManaged { get; set; }
    }
}
