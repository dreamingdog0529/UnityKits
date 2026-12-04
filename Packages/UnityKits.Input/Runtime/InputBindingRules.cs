using System;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    internal static class InputBindingRules
    {
        private const char GroupSeparator = ';';
        private const char DevicePrefix = '<';
        private const char DeviceSuffix = '>';
        private const char PathSeparator = '/';

        public static InputBindingConflict? FindConflict(InputActionAsset asset, InputAction targetAction, int targetBindingIndex)
        {
            var targetBinding = targetAction.bindings[targetBindingIndex];
            var targetPath = targetBinding.effectivePath;
            if (string.IsNullOrEmpty(targetPath))
                return null;

            var targetGroups = targetBinding.groups.AsSpan();

            foreach (var action in asset)
            {
                var bindings = action.bindings;
                for (var i = 0; i < bindings.Count; i++)
                {
                    if (ReferenceEquals(action, targetAction) && i == targetBindingIndex)
                        continue;

                    var binding = bindings[i];
                    if (binding.isComposite)
                        continue;
                    if (!string.Equals(binding.effectivePath, targetPath, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!GroupsOverlap(targetGroups, binding.groups.AsSpan()))
                        continue;

                    return new InputBindingConflict(action, i, targetPath);
                }
            }

            return null;
        }

        public static bool IsDeviceAllowed(InputActionAsset asset, InputBinding targetBinding, string? controlPath)
        {
            if (!TryGetDeviceName(controlPath.AsSpan(), out var deviceName))
                return false;

            var groups = targetBinding.groups.AsSpan();
            if (!HasAnyGroup(groups))
                return true;

            var hasAnyRequirement = false;
            foreach (var scheme in asset.controlSchemes)
            {
                if (!ContainsGroup(groups, scheme.bindingGroup.AsSpan()))
                    continue;

                foreach (var requirement in scheme.deviceRequirements)
                {
                    if (!TryGetDeviceName(requirement.controlPath.AsSpan(), out var allowedDevice))
                        continue;

                    hasAnyRequirement = true;
                    if (allowedDevice.Equals(deviceName, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }

            return !hasAnyRequirement;
        }

        public static bool IsControlAllowed(InputActionAsset asset, InputBinding targetBinding, InputControl control)
        {
            var groups = targetBinding.groups.AsSpan();
            if (!HasAnyGroup(groups))
                return true;

            var hasAnyRequirement = false;
            foreach (var scheme in asset.controlSchemes)
            {
                if (!ContainsGroup(groups, scheme.bindingGroup.AsSpan()))
                    continue;

                foreach (var requirement in scheme.deviceRequirements)
                {
                    if (string.IsNullOrEmpty(requirement.controlPath))
                        continue;

                    hasAnyRequirement = true;
                    if (InputControlPath.MatchesPrefix(requirement.controlPath, control))
                        return true;
                }
            }

            return !hasAnyRequirement;
        }

        public static string ToBindingPath(InputControl control)
        {
            var path = control.path;
            if (string.IsNullOrEmpty(path))
                return string.Empty;

            var separatorIndex = path.IndexOf(PathSeparator, 1);
            // ZString への依存をコアへ増やさず単一確保で済ませるため string.Create を直接使う
            return string.Create(path.Length + 1, (path, separatorIndex), static (span, state) =>
            {
                span[0] = DevicePrefix;
                if (state.separatorIndex < 0)
                {
                    state.path.AsSpan(1).CopyTo(span.Slice(1));
                    span[span.Length - 1] = DeviceSuffix;
                    return;
                }

                var deviceLength = state.separatorIndex - 1;
                state.path.AsSpan(1, deviceLength).CopyTo(span.Slice(1));
                span[1 + deviceLength] = DeviceSuffix;
                state.path.AsSpan(state.separatorIndex).CopyTo(span.Slice(2 + deviceLength));
            });
        }

        public static bool TryGetDeviceName(ReadOnlySpan<char> controlPath, out ReadOnlySpan<char> deviceName)
        {
            if (controlPath.IsEmpty || controlPath[0] != DevicePrefix)
            {
                deviceName = default;
                return false;
            }

            var end = controlPath.IndexOf(DeviceSuffix);
            if (end <= 1)
            {
                deviceName = default;
                return false;
            }

            deviceName = controlPath.Slice(1, end - 1);
            return true;
        }

        private static bool HasAnyGroup(ReadOnlySpan<char> groups)
        {
            var remaining = groups;
            while (!remaining.IsEmpty)
            {
                var separatorIndex = remaining.IndexOf(GroupSeparator);
                ReadOnlySpan<char> token;
                if (separatorIndex < 0)
                {
                    token = remaining.Trim();
                    remaining = default;
                }
                else
                {
                    token = remaining.Slice(0, separatorIndex).Trim();
                    remaining = remaining.Slice(separatorIndex + 1);
                }

                if (!token.IsEmpty)
                    return true;
            }

            return false;
        }

        private static bool ContainsGroup(ReadOnlySpan<char> groups, ReadOnlySpan<char> target)
        {
            var trimmedTarget = target.Trim();
            if (trimmedTarget.IsEmpty)
                return false;

            var remaining = groups;
            while (!remaining.IsEmpty)
            {
                var separatorIndex = remaining.IndexOf(GroupSeparator);
                ReadOnlySpan<char> token;
                if (separatorIndex < 0)
                {
                    token = remaining.Trim();
                    remaining = default;
                }
                else
                {
                    token = remaining.Slice(0, separatorIndex).Trim();
                    remaining = remaining.Slice(separatorIndex + 1);
                }

                if (!token.IsEmpty && token.Equals(trimmedTarget, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static bool GroupsOverlap(ReadOnlySpan<char> first, ReadOnlySpan<char> second)
        {
            if (!HasAnyGroup(first) || !HasAnyGroup(second))
                return true;

            var remaining = first;
            while (!remaining.IsEmpty)
            {
                var separatorIndex = remaining.IndexOf(GroupSeparator);
                ReadOnlySpan<char> token;
                if (separatorIndex < 0)
                {
                    token = remaining.Trim();
                    remaining = default;
                }
                else
                {
                    token = remaining.Slice(0, separatorIndex).Trim();
                    remaining = remaining.Slice(separatorIndex + 1);
                }

                if (!token.IsEmpty && ContainsGroup(second, token))
                    return true;
            }

            return false;
        }
    }
}
