using System;
using System.Globalization;
using System.Security.Cryptography;

namespace UnityKits.SignalRouter
{
    public readonly struct OperationId : IEquatable<OperationId>, IComparable<OperationId>
    {
        private readonly long _value;

        internal OperationId(long value)
        {
            _value = value;
        }

        internal long Value => _value;

        public bool Equals(OperationId other) => _value == other._value;

        public override bool Equals(object obj) => obj is OperationId other && Equals(other);

        public override int GetHashCode() => _value.GetHashCode();

        public int CompareTo(OperationId other) => _value.CompareTo(other._value);

        public override string ToString() => _value.ToString(CultureInfo.InvariantCulture);

        public static bool operator ==(OperationId left, OperationId right) => left.Equals(right);

        public static bool operator !=(OperationId left, OperationId right) => !left.Equals(right);

        public static bool operator <(OperationId left, OperationId right) => left.CompareTo(right) < 0;

        public static bool operator >(OperationId left, OperationId right) => left.CompareTo(right) > 0;

        public static bool operator <=(OperationId left, OperationId right) => left.CompareTo(right) <= 0;

        public static bool operator >=(OperationId left, OperationId right) => left.CompareTo(right) >= 0;
    }

    public readonly struct ContentHash : IEquatable<ContentHash>
    {
        private readonly string _hex;

        private ContentHash(string hex)
        {
            _hex = hex;
        }

        internal static ContentHash FromBytes(byte[] bytes)
        {
            if (bytes == null)
                throw new ArgumentNullException(nameof(bytes));
            using (var sha = SHA256.Create())
            {
                return new ContentHash(ToHex(sha.ComputeHash(bytes)));
            }
        }

        internal static ContentHash FromHex(string hex) => new ContentHash(hex);

        public static ContentHash Parse(string text)
        {
            if (!TryParse(text, out var hash))
                throw new FormatException("A content hash is 64 lowercase hexadecimal characters.");
            return hash;
        }

        public static bool TryParse(string text, out ContentHash hash)
        {
            hash = default;
            if (text == null || text.Length != 64)
                return false;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                var ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!ok)
                    return false;
            }

            hash = new ContentHash(text);
            return true;
        }

        internal static string ToHex(byte[] bytes)
        {
            var chars = new char[bytes.Length * 2];
            const string digits = "0123456789abcdef";
            for (var i = 0; i < bytes.Length; i++)
            {
                chars[i * 2] = digits[bytes[i] >> 4];
                chars[i * 2 + 1] = digits[bytes[i] & 0xF];
            }

            return new string(chars);
        }

        public bool Equals(ContentHash other) => string.Equals(_hex, other._hex, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is ContentHash other && Equals(other);

        public override int GetHashCode() => _hex == null ? 0 : StringComparer.Ordinal.GetHashCode(_hex);

        public override string ToString() => _hex ?? string.Empty;

        public static bool operator ==(ContentHash left, ContentHash right) => left.Equals(right);

        public static bool operator !=(ContentHash left, ContentHash right) => !left.Equals(right);
    }
}
