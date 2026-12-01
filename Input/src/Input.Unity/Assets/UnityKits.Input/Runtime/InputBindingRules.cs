#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    /// <summary>
    /// バインディングの競合判定と、コントロールスキームに対するデバイス判定のロジック。
    /// UI に依存しない純粋な判定だけを集めている。
    /// </summary>
    internal static class InputBindingRules
    {
        /// <summary>
        /// 対象バインディングの現在の実効パスが他のバインディングと競合していれば、その競合先を返す。競合がなければ null。
        /// 競合は「実効パスが同じで、バインディンググループが重なる」場合に判定する。
        /// グループが空のバインディングは全グループ対象として扱い、常に重なるものとする。
        /// コンポジット自体（WASD 等の見出し）は実入力ではないので対象外とし、構成要素は対象に含める。
        /// </summary>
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

        /// <summary>
        /// 入力パス（例: "&lt;Gamepad&gt;/buttonSouth"）のデバイスが、対象バインディングのコントロールスキームで使えるかどうか。
        /// 対象バインディングにグループが無い、または対応するスキームが見つからない場合は制限なしとして true を返す。
        /// </summary>
        public static bool IsDeviceAllowed(InputActionAsset asset, InputBinding targetBinding, string? controlPath)
        {
            var deviceName = GetDeviceName(controlPath);
            if (deviceName == null)
                return false;

            var allowedDevices = GetAllowedDeviceNames(asset, targetBinding);
            return allowedDevices == null || allowedDevices.Contains(deviceName);
        }

        /// <summary>入力パスの先頭にあるデバイス名（"&lt;Keyboard&gt;/space" なら "Keyboard"）を取り出す。取り出せなければ null</summary>
        public static string? GetDeviceName(string? controlPath)
        {
            if (string.IsNullOrEmpty(controlPath))
                return null;
            if (controlPath[0] != '<')
                return null;

            var end = controlPath.IndexOf('>');
            return end > 1 ? controlPath.Substring(1, end - 1) : null;
        }

        /// <summary>バインディンググループの文字列（";" 区切り）をグループ名の列に分解する</summary>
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
            // グループが空のバインディングは全グループ対象なので、常に重なる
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
