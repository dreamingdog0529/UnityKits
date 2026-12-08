using System;

namespace UnityKits.Input
{
    internal static class InputBindingPathRules
    {
        private const char GroupSeparator = ';';
        private const char DevicePrefix = '<';
        private const char DeviceSuffix = '>';
        private const char PathSeparator = '/';
        private const int StackAllocThreshold = 256;

        public static string FormatControlPathAsBindingPath(string? controlPath)
        {
            if (string.IsNullOrEmpty(controlPath))
                return string.Empty;

            var path = controlPath!;
            if (path[0] == DevicePrefix)
                return path;

            var startIndex = path[0] == PathSeparator ? 1 : 0;
            if (startIndex >= path.Length)
                return string.Empty;

            var separatorIndex = path.IndexOf(PathSeparator, startIndex);
            var resultLength = path.Length - startIndex + 2;

            Span<char> buffer =
                resultLength <= StackAllocThreshold ? stackalloc char[resultLength] : new char[resultLength];
            buffer[0] = DevicePrefix;

            if (separatorIndex < 0)
            {
                path.AsSpan(startIndex).CopyTo(buffer.Slice(1));
                buffer[resultLength - 1] = DeviceSuffix;
                return new string(buffer);
            }

            var deviceLength = separatorIndex - startIndex;
            path.AsSpan(startIndex, deviceLength).CopyTo(buffer.Slice(1));
            buffer[1 + deviceLength] = DeviceSuffix;
            path.AsSpan(separatorIndex).CopyTo(buffer.Slice(2 + deviceLength));
            return new string(buffer);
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
