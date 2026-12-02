#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    internal static class InputBindingRules
    {
        public static InputBindingConflict? FindConflict(InputActionAsset asset, InputAction targetAction, int targetBindingIndex)
        {
            var targetBinding = targetAction.bindings[targetBindingIndex];
            var targetPath = targetBinding.effectivePath;
            if (string.IsNullOrEmpty(targetPath))
                return null;

            var targetGroups = SplitGroups(targetBinding.groups);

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
                    if (!GroupsOverlap(targetGroups, SplitGroups(binding.groups)))
                        continue;

                    return new InputBindingConflict(action, i, targetPath);
                }
            }

            return null;
        }

        public static bool IsDeviceAllowed(InputActionAsset asset, InputBinding targetBinding, string? controlPath)
        {
            var deviceName = GetDeviceName(controlPath);
            if (deviceName == null)
                return false;

            var allowedDevices = GetAllowedDeviceNames(asset, targetBinding);
            return allowedDevices == null || allowedDevices.Contains(deviceName);
        }

        public static bool IsControlAllowed(InputActionAsset asset, InputBinding targetBinding, InputControl control)
        {
            var requirementPaths = GetRequirementPaths(asset, targetBinding);
            if (requirementPaths == null)
                return true;

            foreach (var requirementPath in requirementPaths)
            {
                if (InputControlPath.MatchesPrefix(requirementPath, control))
                    return true;
            }

            return false;
        }

        public static string ToBindingPath(InputControl control)
        {
            var path = control.path;
            var separatorIndex = path.IndexOf('/', 1);
            if (separatorIndex < 0)
                return "<" + path.Substring(1) + ">";

            return "<" + path.Substring(1, separatorIndex - 1) + ">" + path.Substring(separatorIndex);
        }

        public static string? GetDeviceName(string? controlPath)
        {
            if (string.IsNullOrEmpty(controlPath))
                return null;
            if (controlPath[0] != '<')
                return null;

            var end = controlPath.IndexOf('>');
            return end > 1 ? controlPath.Substring(1, end - 1) : null;
        }

        public static IReadOnlyList<string> SplitGroups(string? groups)
        {
            if (string.IsNullOrEmpty(groups))
                return Array.Empty<string>();

            var parts = groups.Split(';');
            var result = new List<string>(parts.Length);
            foreach (var part in parts)
            {
                var trimmed = part.Trim();
                if (trimmed.Length > 0)
                    result.Add(trimmed);
            }

            return result;
        }

        private static HashSet<string>? GetAllowedDeviceNames(InputActionAsset asset, InputBinding targetBinding)
        {
            var groups = SplitGroups(targetBinding.groups);
            if (groups.Count == 0)
                return null;

            HashSet<string>? allowed = null;
            foreach (var scheme in asset.controlSchemes)
            {
                if (!ContainsGroup(groups, scheme.bindingGroup))
                    continue;

                foreach (var requirement in scheme.deviceRequirements)
                {
                    var name = GetDeviceName(requirement.controlPath);
                    if (name == null)
                        continue;

                    allowed ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    allowed.Add(name);
                }
            }

            return allowed;
        }

        private static List<string>? GetRequirementPaths(InputActionAsset asset, InputBinding targetBinding)
        {
            var groups = SplitGroups(targetBinding.groups);
            if (groups.Count == 0)
                return null;

            List<string>? paths = null;
            foreach (var scheme in asset.controlSchemes)
            {
                if (!ContainsGroup(groups, scheme.bindingGroup))
                    continue;

                foreach (var requirement in scheme.deviceRequirements)
                {
                    if (string.IsNullOrEmpty(requirement.controlPath))
                        continue;

                    paths ??= new List<string>();
                    paths.Add(requirement.controlPath);
                }
            }

            return paths;
        }

        private static bool ContainsGroup(IReadOnlyList<string> groups, string group)
        {
            for (var i = 0; i < groups.Count; i++)
            {
                if (string.Equals(groups[i], group, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static bool GroupsOverlap(IReadOnlyList<string> first, IReadOnlyList<string> second)
        {
            if (first.Count == 0 || second.Count == 0)
                return true;

            foreach (var group in first)
            {
                if (ContainsGroup(second, group))
                    return true;
            }

            return false;
        }
    }
}
