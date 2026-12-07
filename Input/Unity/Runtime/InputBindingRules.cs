using System;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    internal static class InputBindingRules
    {
        public static InputBindingConflict? FindConflict(
            InputActionAsset asset,
            InputAction targetAction,
            int targetBindingIndex
        )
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
                    if (!InputBindingPathRules.GroupsOverlap(targetGroups, binding.groups.AsSpan()))
                        continue;

                    return new InputBindingConflict(action, i, targetPath);
                }
            }

            return null;
        }

        public static bool IsDeviceAllowed(InputActionAsset asset, InputBinding targetBinding, string? controlPath)
        {
            if (!InputBindingPathRules.TryGetDeviceName(controlPath.AsSpan(), out var deviceName))
                return false;

            var groups = targetBinding.groups.AsSpan();
            if (!InputBindingPathRules.HasAnyGroup(groups))
                return true;

            var hasAnyRequirement = false;
            foreach (var scheme in asset.controlSchemes)
            {
                if (!InputBindingPathRules.ContainsGroup(groups, scheme.bindingGroup.AsSpan()))
                    continue;

                foreach (var requirement in scheme.deviceRequirements)
                {
                    if (
                        !InputBindingPathRules.TryGetDeviceName(requirement.controlPath.AsSpan(), out var allowedDevice)
                    )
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
            if (!InputBindingPathRules.HasAnyGroup(groups))
                return true;

            var hasAnyRequirement = false;
            foreach (var scheme in asset.controlSchemes)
            {
                if (!InputBindingPathRules.ContainsGroup(groups, scheme.bindingGroup.AsSpan()))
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
            return InputBindingPathRules.FormatControlPathAsBindingPath(control.path);
        }
    }
}
