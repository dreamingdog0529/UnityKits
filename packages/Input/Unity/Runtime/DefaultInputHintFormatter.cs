using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public sealed class DefaultInputHintFormatter : IInputHintFormatter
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
        private const string KeyboardLayout = "Keyboard";
        private const string MouseLayout = "Mouse";
        private const string PointerLayout = "Pointer";
        private const string TouchscreenLayout = "Touchscreen";

        private const string XboxPrefix = "xbox";
        private const string PlayStationPrefix = "playstation";
        private const string SwitchPrefix = "switch";
        private const string GamepadPrefix = "gamepad";
        private const string KeyboardPrefix = "keyboard";
        private const string MousePrefix = "mouse";
        private const string TouchPrefix = "touch";
        private const string UnknownPrefix = "unknown";

        private const string ChordSeparator = " + ";
        private const string CompositeSeparator = "/";
        private const char PathSeparator = '/';
        private const char DevicePrefix = '<';
        private const char DeviceSuffix = '>';

        public static DefaultInputHintFormatter Default { get; } = new();

        public DefaultInputHintFormatter() { }

        public string FormatGlyphKey(
            InputDeviceFamily deviceFamily,
            string? deviceLayoutName,
            string controlPath,
            string controlName
        )
        {
            var effectiveLayout = !string.IsNullOrWhiteSpace(deviceLayoutName)
                ? deviceLayoutName!.Trim()
                : ExtractDeviceLayout(controlPath);

            var prefix = ResolvePrefix(deviceFamily, effectiveLayout);
            var normalizedControl = NormalizeControlSegment(controlName);
            if (string.IsNullOrEmpty(normalizedControl))
                normalizedControl = NormalizeControlSegment(ExtractControlPathWithoutDevice(controlPath));

            if (string.IsNullOrEmpty(normalizedControl))
                normalizedControl = UnknownPrefix;

            return string.Concat(prefix, CompositeSeparator, normalizedControl);
        }

        public string FormatPartDisplayText(
            string rawDisplayText,
            InputDeviceFamily deviceFamily,
            string controlPath,
            string controlName
        )
        {
            if (!string.IsNullOrWhiteSpace(rawDisplayText))
                return rawDisplayText.Trim();

            if (!string.IsNullOrWhiteSpace(controlName))
                return controlName.Trim();

            var fallback = ExtractControlPathWithoutDevice(controlPath);
            return !string.IsNullOrEmpty(fallback) ? fallback : (controlPath ?? string.Empty).Trim();
        }

        public string FormatCompositeDisplayText(InputHintKind kind, IReadOnlyList<InputHintPart> parts)
        {
            if (parts is null)
                throw new ArgumentNullException(nameof(parts));

            if (parts.Count == 0)
                return string.Empty;

            if (parts.Count == 1)
                return parts[0].DisplayText;

            var separator = kind == InputHintKind.CompositeChord ? ChordSeparator : CompositeSeparator;
            var builder = new StringBuilder();
            for (var i = 0; i < parts.Count; i++)
            {
                var text = parts[i].DisplayText;
                if (string.IsNullOrEmpty(text))
                    continue;

                if (builder.Length > 0)
                    builder.Append(separator);

                builder.Append(text);
            }

            return builder.ToString();
        }

        internal static InputDeviceFamily ResolveDeviceFamilyFromLayout(string? layout)
        {
            if (string.IsNullOrWhiteSpace(layout))
                return InputDeviceFamily.Unknown;

            var trimmed = layout!.Trim();

            if (IsBasedOn(trimmed, TouchscreenLayout))
                return InputDeviceFamily.Touch;

            if (IsMouseLayout(trimmed) || IsBasedOn(trimmed, KeyboardLayout))
                return InputDeviceFamily.KeyboardMouse;

            if (IsXboxLayout(trimmed))
                return InputDeviceFamily.Xbox;

            if (IsPlayStationLayout(trimmed))
                return InputDeviceFamily.PlayStation;

            if (IsSwitchLayout(trimmed))
                return InputDeviceFamily.NintendoSwitch;

            if (IsBasedOn(trimmed, GamepadLayout))
                return InputDeviceFamily.GenericGamepad;

            return InputDeviceFamily.Unknown;
        }

        internal static int MatchLayoutToFamilyScore(string? layout, InputDeviceFamily family)
        {
            if (string.IsNullOrWhiteSpace(layout) || family == InputDeviceFamily.Unknown)
                return 0;

            var trimmed = layout!.Trim();
            switch (family)
            {
                case InputDeviceFamily.KeyboardMouse:
                    return (IsBasedOn(trimmed, KeyboardLayout) || IsMouseLayout(trimmed)) ? 2 : 0;

                case InputDeviceFamily.Touch:
                    return IsBasedOn(trimmed, TouchscreenLayout) ? 2 : 0;

                case InputDeviceFamily.Xbox:
                    if (IsXboxLayout(trimmed))
                        return 2;
                    return IsGenericGamepadBase(trimmed) ? 1 : 0;

                case InputDeviceFamily.PlayStation:
                    if (IsPlayStationLayout(trimmed))
                        return 2;
                    return IsGenericGamepadBase(trimmed) ? 1 : 0;

                case InputDeviceFamily.NintendoSwitch:
                    if (IsSwitchLayout(trimmed))
                        return 2;
                    return IsGenericGamepadBase(trimmed) ? 1 : 0;

                case InputDeviceFamily.GenericGamepad:
                    if (IsGenericGamepadBase(trimmed))
                        return 2;
                    return (
                        IsBasedOn(trimmed, GamepadLayout)
                        && !IsXboxLayout(trimmed)
                        && !IsPlayStationLayout(trimmed)
                        && !IsSwitchLayout(trimmed)
                    )
                        ? 1
                        : 0;

                default:
                    return 0;
            }
        }

        internal static string? ExtractDeviceLayout(string? controlPath)
        {
            if (string.IsNullOrEmpty(controlPath))
                return null;

            return InputBindingPathRules.TryGetDeviceName(controlPath.AsSpan(), out var deviceName)
                ? deviceName.ToString()
                : null;
        }

        internal static string ExtractControlPathWithoutDevice(string? controlPath)
        {
            if (string.IsNullOrWhiteSpace(controlPath))
                return string.Empty;

            var trimmed = controlPath!.Trim();
            if (trimmed[0] == DevicePrefix)
            {
                var closeIndex = trimmed.IndexOf(DeviceSuffix);
                if (closeIndex >= 0 && closeIndex + 1 < trimmed.Length)
                    trimmed = trimmed.Substring(closeIndex + 1);
                else
                    return string.Empty;
            }

            return trimmed.Trim(PathSeparator);
        }

        private static string ResolvePrefix(InputDeviceFamily deviceFamily, string? layout)
        {
            switch (deviceFamily)
            {
                case InputDeviceFamily.Xbox:
                    return XboxPrefix;

                case InputDeviceFamily.PlayStation:
                    return PlayStationPrefix;

                case InputDeviceFamily.NintendoSwitch:
                    return SwitchPrefix;

                case InputDeviceFamily.GenericGamepad:
                    return GamepadPrefix;

                case InputDeviceFamily.Touch:
                    return TouchPrefix;

                case InputDeviceFamily.KeyboardMouse:
                    return IsMouseLayout(layout) ? MousePrefix : KeyboardPrefix;

                default:
                    return ResolvePrefixFromLayout(layout);
            }
        }

        private static string ResolvePrefixFromLayout(string? layout)
        {
            if (string.IsNullOrWhiteSpace(layout))
                return UnknownPrefix;

            var trimmed = layout!.Trim();
            if (IsBasedOn(trimmed, TouchscreenLayout))
                return TouchPrefix;
            if (IsMouseLayout(trimmed))
                return MousePrefix;
            if (IsBasedOn(trimmed, KeyboardLayout))
                return KeyboardPrefix;
            if (IsXboxLayout(trimmed))
                return XboxPrefix;
            if (IsPlayStationLayout(trimmed))
                return PlayStationPrefix;
            if (IsSwitchLayout(trimmed))
                return SwitchPrefix;
            if (IsBasedOn(trimmed, GamepadLayout))
                return GamepadPrefix;

            return trimmed.ToLowerInvariant();
        }

        private static string NormalizeControlSegment(string? segment)
        {
            if (string.IsNullOrWhiteSpace(segment))
                return string.Empty;

            var trimmed = segment!.Trim().Trim(PathSeparator);
            if (trimmed.Length == 0)
                return string.Empty;

            // 先頭や途中に余分なスラッシュが連続していても決定論的なパスに正規化する
            if (trimmed.IndexOf("//", StringComparison.Ordinal) < 0)
                return trimmed;

            var builder = new StringBuilder(trimmed.Length);
            var previousWasSlash = false;
            for (var i = 0; i < trimmed.Length; i++)
            {
                var ch = trimmed[i];
                if (ch == PathSeparator)
                {
                    if (previousWasSlash)
                        continue;

                    previousWasSlash = true;
                }
                else
                {
                    previousWasSlash = false;
                }

                builder.Append(ch);
            }

            return builder.ToString();
        }

        private static bool IsMouseLayout(string? layout)
        {
            if (string.IsNullOrWhiteSpace(layout))
                return false;

            var trimmed = layout!.Trim();
            if (IsBasedOn(trimmed, MouseLayout))
                return true;

            return IsBasedOn(trimmed, PointerLayout) && !IsBasedOn(trimmed, TouchscreenLayout);
        }

        private static bool IsXboxLayout(string layout)
        {
            return IsBasedOn(layout, XInputControllerLayout)
                || IsBasedOn(layout, XboxGamepadLayout)
                || IsBasedOn(layout, XboxGamepadMacOSLayout)
                || IsBasedOn(layout, XboxOneGamepadAndroidLayout)
                || IsBasedOn(layout, XboxOneGampadiOSLayout);
        }

        private static bool IsPlayStationLayout(string layout)
        {
            return IsBasedOn(layout, DualShockGamepadLayout)
                || IsBasedOn(layout, DualSenseGamepadHIDLayout)
                || IsBasedOn(layout, DualSenseGampadiOSLayout);
        }

        private static bool IsSwitchLayout(string layout)
        {
            return IsBasedOn(layout, SwitchProControllerHIDLayout) || IsBasedOn(layout, SwitchProGamepadiOSLayout);
        }

        private static bool IsGenericGamepadBase(string layout)
        {
            return string.Equals(layout, GamepadLayout, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsBasedOn(string layout, string baseLayout)
        {
            return string.Equals(layout, baseLayout, StringComparison.OrdinalIgnoreCase)
                || InputSystem.IsFirstLayoutBasedOnSecond(layout, baseLayout);
        }
    }
}
