using System;

namespace UnityKits.Input
{
    internal static class InputBindingPathRules
    {
        private const char GroupSeparator = ';';
        private const char DevicePrefix = '<';
        private const char DeviceSuffix = '>';
        private const char PathSeparator = '/';

        public static string FormatControlPathAsBindingPath(string? controlPath)
        {
            if (string.IsNullOrEmpty(controlPath))
                return string.Empty;

            var path = controlPath!;
            var separatorIndex = path.IndexOf(PathSeparator, 1);
            var chars = new char[path.Length + 1];
            chars[0] = DevicePrefix;

            if (separatorIndex < 0)
            {
                path.AsSpan(1).CopyTo(chars.AsSpan(1));
                chars[chars.Length - 1] = DeviceSuffix;
                return new string(chars);
            }

            var deviceLength = separatorIndex - 1;
            path.AsSpan(1, deviceLength).CopyTo(chars.AsSpan(1));
            chars[1 + deviceLength] = DeviceSuffix;
            path.AsSpan(separatorIndex).CopyTo(chars.AsSpan(2 + deviceLength));
            return new string(chars);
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

        public static bool HasAnyGroup(ReadOnlySpan<char> groups)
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

        public static bool ContainsGroup(ReadOnlySpan<char> groups, ReadOnlySpan<char> target)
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

        public static bool GroupsOverlap(ReadOnlySpan<char> first, ReadOnlySpan<char> second)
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
