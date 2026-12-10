using System;
using System.Globalization;
using System.Text;

namespace UnityKits.Localization
{
    public readonly struct LocaleCode : IEquatable<LocaleCode>, IComparable<LocaleCode>
    {
        public static readonly LocaleCode Empty;

        private readonly string? _value;

        private LocaleCode(string value)
        {
            _value = value;
        }

        public string Value => _value ?? string.Empty;

        public bool IsEmpty => string.IsNullOrEmpty(_value);

        public static LocaleCode Parse(string value)
        {
            if (!TryParse(value, out var locale))
            {
                throw new FormatException($"Invalid BCP 47 locale code: '{value}'.");
            }

            return locale;
        }

        public static bool TryParse(string? value, out LocaleCode locale)
        {
            locale = Empty;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var trimmed = value.Trim().Replace('_', '-');
            var parts = trimmed.Split('-');
            var builder = new StringBuilder(trimmed.Length);

            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                if (part.Length == 0 || !IsAsciiAlphanumeric(part))
                {
                    return false;
                }

                if (i > 0)
                {
                    builder.Append('-');
                }

                if (i == 0)
                {
                    if (part.Length < 2 || !IsAsciiLetters(part))
                    {
                        return false;
                    }

                    builder.Append(part.ToLowerInvariant());
                }
                else if (part.Length == 4 && IsAsciiLetters(part))
                {
                    builder.Append(char.ToUpperInvariant(part[0]));
                    builder.Append(part.Substring(1).ToLowerInvariant());
                }
                else if ((part.Length == 2 && IsAsciiLetters(part)) || (part.Length == 3 && IsAsciiDigits(part)))
                {
                    builder.Append(part.ToUpperInvariant());
                }
                else
                {
                    builder.Append(part.ToLowerInvariant());
                }
            }

            locale = new LocaleCode(builder.ToString());
            return true;
        }

        public bool TryGetParent(out LocaleCode parent)
        {
            if (IsEmpty)
            {
                parent = Empty;
                return false;
            }

            var lastDash = Value.LastIndexOf('-');
            if (lastDash <= 0)
            {
                parent = Empty;
                return false;
            }

            parent = new LocaleCode(Value.Substring(0, lastDash));
            return true;
        }

        public CultureInfo ToCultureInfo()
        {
            if (IsEmpty)
            {
                return CultureInfo.InvariantCulture;
            }

            var current = this;
            while (!current.IsEmpty)
            {
                try
                {
                    return CultureInfo.GetCultureInfo(current.Value);
                }
                catch (CultureNotFoundException)
                {
                    if (!current.TryGetParent(out current))
                    {
                        break;
                    }
                }
            }

            return CultureInfo.InvariantCulture;
        }

        public bool Equals(LocaleCode other)
        {
            return string.Equals(Value, other.Value, StringComparison.OrdinalIgnoreCase);
        }

        public override bool Equals(object? obj)
        {
            return obj is LocaleCode other && Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.OrdinalIgnoreCase.GetHashCode(Value);
        }

        public int CompareTo(LocaleCode other)
        {
            return string.Compare(Value, other.Value, StringComparison.OrdinalIgnoreCase);
        }

        public override string ToString()
        {
            return Value;
        }

        public static bool operator ==(LocaleCode left, LocaleCode right) => left.Equals(right);

        public static bool operator !=(LocaleCode left, LocaleCode right) => !left.Equals(right);

        public static bool operator <(LocaleCode left, LocaleCode right) => left.CompareTo(right) < 0;

        public static bool operator <=(LocaleCode left, LocaleCode right) => left.CompareTo(right) <= 0;

        public static bool operator >(LocaleCode left, LocaleCode right) => left.CompareTo(right) > 0;

        public static bool operator >=(LocaleCode left, LocaleCode right) => left.CompareTo(right) >= 0;

        private static bool IsAsciiAlphanumeric(string text)
        {
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                var isLetter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                var isDigit = c >= '0' && c <= '9';
                if (!isLetter && !isDigit)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsAsciiLetters(string text)
        {
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsAsciiDigits(string text)
        {
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c < '0' || c > '9')
                {
                    return false;
                }
            }

            return true;
        }
    }
}
