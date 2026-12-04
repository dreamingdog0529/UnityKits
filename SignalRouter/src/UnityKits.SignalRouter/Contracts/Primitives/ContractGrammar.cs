using System;
using System.Globalization;

namespace UnityKits.SignalRouter
{
    public static class ContractGrammar
    {
        public const int MaxIdentifierLength = 1024;

        public const int MaxCodeLength = 128;

        public const string DefaultVersion = "1.0";

        public static bool IsValidIdentifier(string? value)
        {
            if (string.IsNullOrEmpty(value) || value!.Length > MaxIdentifierLength)
            {
                return false;
            }

            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (char.IsControl(c))
                {
                    return false;
                }

                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
                    {
                        return false;
                    }

                    i++;
                }
                else if (char.IsLowSurrogate(c))
                {
                    return false;
                }
            }

            return true;
        }

        public static string ValidateIdentifier(string value, string parameterName)
        {
            if (value == null)
            {
                throw new ArgumentNullException(parameterName);
            }

            if (value.Length == 0)
            {
                throw new ArgumentException("Identifier must not be empty.", parameterName);
            }

            if (value.Length > MaxIdentifierLength)
            {
                throw new ArgumentException($"Identifier must not exceed {MaxIdentifierLength} characters.", parameterName);
            }

            foreach (var character in value)
            {
                if (char.IsControl(character))
                {
                    throw new ArgumentException("Identifier must not contain control characters.", parameterName);
                }
            }

            ValidateScalarText(value, parameterName);
            return value;
        }

        public static string ValidateScalarText(string value, string parameterName)
        {
            if (value == null)
            {
                throw new ArgumentNullException(parameterName);
            }

            for (var i = 0; i < value.Length; i++)
            {
                if (char.IsHighSurrogate(value[i]))
                {
                    if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
                    {
                        throw new ArgumentException("Text must not contain unpaired surrogates.", parameterName);
                    }

                    i++;
                }
                else if (char.IsLowSurrogate(value[i]))
                {
                    throw new ArgumentException("Text must not contain unpaired surrogates.", parameterName);
                }
            }

            return value;
        }

        public static string ValidateCode(string value, string parameterName)
        {
            if (value == null)
            {
                throw new ArgumentNullException(parameterName);
            }

            if (value.Length == 0)
            {
                throw new ArgumentException("Code must not be empty.", parameterName);
            }

            if (value.Length > MaxCodeLength)
            {
                throw new ArgumentException($"Code must not exceed {MaxCodeLength} characters.", parameterName);
            }

            foreach (var character in value)
            {
                var isAsciiLetterOrDigit = (character >= 'A' && character <= 'Z') || (character >= 'a' && character <= 'z') || (character >= '0' && character <= '9');
                if (!isAsciiLetterOrDigit)
                {
                    throw new ArgumentException("Code must contain only ASCII letters and digits.", parameterName);
                }
            }

            return value;
        }

        public static string ValidateVersion(string value, string parameterName)
        {
            if (value == null)
            {
                throw new ArgumentNullException(parameterName);
            }

            if (!TryParseVersion(value, out var major, out var minor))
            {
                throw new ArgumentException("Version must have the form '<major>.<minor>' with non-negative integers.", parameterName);
            }

            return FormatVersion(major, minor);
        }

        public static bool TryParseVersion(string? value, out int major, out int minor)
        {
            major = 0;
            minor = 0;
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            var dot = value!.IndexOf('.');
            if (dot <= 0 || dot == value.Length - 1 || value.IndexOf('.', dot + 1) >= 0)
            {
                return false;
            }

            var left = value.Substring(0, dot);
            var right = value.Substring(dot + 1);
            if (!int.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out major) || !int.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out minor))
            {
                return false;
            }

            return major >= 0 && minor >= 0;
        }

        public static string FormatVersion(int major, int minor)
        {
            if (major < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(major), "Major version must be non-negative.");
            }

            if (minor < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(minor), "Minor version must be non-negative.");
            }

            return major.ToString(CultureInfo.InvariantCulture) + "." + minor.ToString(CultureInfo.InvariantCulture);
        }

        public static int CompareVersions(string left, string right)
        {
            if (TryParseVersion(left, out var leftMajor, out var leftMinor) && TryParseVersion(right, out var rightMajor, out var rightMinor))
            {
                var majorComparison = leftMajor.CompareTo(rightMajor);
                return majorComparison != 0 ? majorComparison : leftMinor.CompareTo(rightMinor);
            }

            return string.CompareOrdinal(left, right);
        }

        internal static bool SequenceEquals<T>(System.Collections.Immutable.ImmutableArray<T> left, System.Collections.Immutable.ImmutableArray<T> right)
        {
            if (left.Length != right.Length)
            {
                return false;
            }

            var comparer = System.Collections.Generic.EqualityComparer<T>.Default;
            for (var index = 0; index < left.Length; index++)
            {
                if (!comparer.Equals(left[index], right[index]))
                {
                    return false;
                }
            }

            return true;
        }

        internal static int SequenceHash<T>(System.Collections.Immutable.ImmutableArray<T> values)
        {
            var comparer = System.Collections.Generic.EqualityComparer<T>.Default;
            var hash = 17;
            foreach (var value in values)
            {
                hash = CombineHashes(hash, value == null ? 0 : comparer.GetHashCode(value));
            }

            return hash;
        }

        public static int CombineHashes(int first, int second)
        {
            unchecked
            {
                return (first * 397) ^ second;
            }
        }
    }
}
