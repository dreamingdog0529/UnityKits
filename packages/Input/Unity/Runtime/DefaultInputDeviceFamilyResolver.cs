using System;
using UnityEngine.InputSystem;
using UnityKits.Input.OnScreenControls;

namespace UnityKits.Input
{
    internal sealed class DefaultInputDeviceFamilyResolver : IInputDeviceFamilyResolver
    {
        private const string XInputControllerLayout = "XInputController";
        private const string XboxGamepadLayout = "XboxGamepad";
        private const string XboxGamepadMacOSLayout = "XboxGamepadMacOS";
        private const string XboxOneGamepadAndroidLayout = "XboxOneGamepadAndroid";
        private const string XboxOneGampadiOSLayout = "XboxOneGampadiOS";
        private const string DualShockGamepadLayout = "DualShockGamepad";
        private const string DualSenseGamepadHIDLayout = "DualSenseGamepadHID";
        private const string DualSenseGampadiOSLayout = "DualSenseGampadiOS";
        private const string SwitchProControllerHIDLayout = "SwitchProControllerHID";
        private const string SwitchProGamepadiOSLayout = "SwitchProGamepadiOS";
        private const string GamepadLayout = "Gamepad";

        internal static DefaultInputDeviceFamilyResolver Instance { get; } = new();

        private DefaultInputDeviceFamilyResolver() { }

        public InputDeviceFamily Resolve(InputDevice device)
        {
            if (device is null)
                throw new ArgumentNullException(nameof(device));

            if (OnScreenDevicePool.IsOnScreenDevice(device))
                return InputDeviceFamily.Touch;

            if (device is Touchscreen)
                return InputDeviceFamily.Touch;

            if (device is Keyboard or Mouse or Pointer)
                return InputDeviceFamily.KeyboardMouse;

            var layout = device.layout;
            if (!string.IsNullOrEmpty(layout))
            {
                if (
                    IsBasedOn(layout, XInputControllerLayout)
                    || IsBasedOn(layout, XboxGamepadLayout)
                    || IsBasedOn(layout, XboxGamepadMacOSLayout)
                    || IsBasedOn(layout, XboxOneGamepadAndroidLayout)
                    || IsBasedOn(layout, XboxOneGampadiOSLayout)
                )
                {
                    return InputDeviceFamily.Xbox;
                }

                if (
                    IsBasedOn(layout, DualShockGamepadLayout)
                    || IsBasedOn(layout, DualSenseGamepadHIDLayout)
                    || IsBasedOn(layout, DualSenseGampadiOSLayout)
                )
                {
                    return InputDeviceFamily.PlayStation;
                }

                if (IsBasedOn(layout, SwitchProControllerHIDLayout) || IsBasedOn(layout, SwitchProGamepadiOSLayout))
                {
                    return InputDeviceFamily.NintendoSwitch;
                }

                if (IsBasedOn(layout, GamepadLayout))
                    return InputDeviceFamily.GenericGamepad;
            }

            if (device is Gamepad)
                return InputDeviceFamily.GenericGamepad;

            return InputDeviceFamily.Unknown;
        }

        private static bool IsBasedOn(string layout, string baseLayout)
        {
            return string.Equals(layout, baseLayout, StringComparison.OrdinalIgnoreCase)
                || InputSystem.IsFirstLayoutBasedOnSecond(layout, baseLayout);
        }
    }
}
