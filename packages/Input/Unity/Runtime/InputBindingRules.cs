using System;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    internal static class InputBindingRules
    {
        public static InputBindingConflict? FindConflict(
            InputActionAsset asset,
            InputAction targetAction,
            int targetBindingIndex,
            RebindConflictScope scope = RebindConflictScope.SameActionMap
        )
        {
            var targetBinding = targetAction.bindings[targetBindingIndex];
            return FindConflict(asset, targetAction, targetBindingIndex, targetBinding.effectivePath, scope);
        }

        public static InputBindingConflict? FindConflict(
            InputActionAsset asset,
            InputAction targetAction,
            int targetBindingIndex,
            string? candidatePath,
            RebindConflictScope scope = RebindConflictScope.SameActionMap
        )
        {
            if (string.IsNullOrEmpty(candidatePath))
                return null;

            var targetBinding = targetAction.bindings[targetBindingIndex];
            var targetGroups = targetBinding.groups.AsSpan();

            if (scope == RebindConflictScope.SameActionMap)
            {
                var targetMap = targetAction.actionMap;
                return targetMap is null
                    ? null
                    : FindConflictInMap(targetMap, targetAction, targetBindingIndex, candidatePath!, targetGroups);
            }

            if (scope != RebindConflictScope.EntireAsset)
                throw new ArgumentOutOfRangeException(nameof(scope), scope, "未定義の競合走査範囲が指定されました。");

            var maps = asset.actionMaps;
            for (var m = 0; m < maps.Count; m++)
            {
                var conflict = FindConflictInMap(
                    maps[m],
                    targetAction,
                    targetBindingIndex,
                    candidatePath!,
                    targetGroups
                );
                if (conflict is not null)
                    return conflict;
            }

            return null;
        }

        private static InputBindingConflict? FindConflictInMap(
            InputActionMap map,
            InputAction targetAction,
            int targetBindingIndex,
            string candidatePath,
            ReadOnlySpan<char> targetGroups
        )
        {
            var actions = map.actions;
            for (var a = 0; a < actions.Count; a++)
            {
                var action = actions[a];
                var bindings = action.bindings;
                for (var i = 0; i < bindings.Count; i++)
                {
                    if (ReferenceEquals(action, targetAction) && i == targetBindingIndex)
                        continue;

                    var binding = bindings[i];
                    if (binding.isComposite)
                        continue;
                    if (!string.Equals(binding.effectivePath, candidatePath, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!InputBindingPathRules.GroupsOverlap(targetGroups, binding.groups.AsSpan()))
                        continue;

                    return new InputBindingConflict(action, i, candidatePath);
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
            string? deviceNameString = null;
            var schemes = asset.controlSchemes;
            for (var s = 0; s < schemes.Count; s++)
            {
                var scheme = schemes[s];
                if (!InputBindingPathRules.ContainsGroup(groups, scheme.bindingGroup.AsSpan()))
                    continue;

                var requirements = scheme.deviceRequirements;
                for (var r = 0; r < requirements.Count; r++)
                {
                    if (
                        !InputBindingPathRules.TryGetDeviceName(
                            requirements[r].controlPath.AsSpan(),
                            out var allowedDevice
                        )
                    )
                        continue;

                    hasAnyRequirement = true;
                    if (allowedDevice.Equals(deviceName, StringComparison.OrdinalIgnoreCase))
                        return true;

                    deviceNameString ??= deviceName.ToString();
                    if (InputSystem.IsFirstLayoutBasedOnSecond(deviceNameString, allowedDevice.ToString()))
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
