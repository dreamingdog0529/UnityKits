using System;

namespace UnityKits.Assets
{
    public enum AddressableAssetIdKind
    {
        Address,

        Guid,
    }

    public readonly struct AddressableAssetId : IEquatable<AddressableAssetId>
    {
        private const int GuidHexLength = 32;

        private readonly string? _value;

        private AddressableAssetId(AddressableAssetIdKind kind, string value)
        {
            Kind = kind;
            _value = value;
        }

        public AddressableAssetIdKind Kind { get; }

        public string Value => _value ?? string.Empty;

        public bool IsGuid => Kind == AddressableAssetIdKind.Guid;

        public static AddressableAssetId FromAddress(string address)
        {
            ThrowIfNullOrEmpty(address, nameof(address));

            if (HasGuidShape(address))
            {
                throw new ArgumentException("The value has the shape of a GUID. Use FromGuid so the kind stays unambiguous.", nameof(address));
            }

            return new AddressableAssetId(AddressableAssetIdKind.Address, address);
        }

        public static AddressableAssetId FromGuid(string guid)
        {
            ThrowIfNullOrEmpty(guid, nameof(guid));

            string normalized = guid.Replace("-", string.Empty).ToLowerInvariant();
            if (normalized.Length != GuidHexLength || !IsHex(normalized))
            {
                throw new ArgumentException("Value is not a valid asset GUID (32 hexadecimal digits).", nameof(guid));
            }

            return new AddressableAssetId(AddressableAssetIdKind.Guid, normalized);
        }

        public override string ToString()
        {
            return Value;
        }

        public bool Equals(AddressableAssetId other)
        {
            return Kind == other.Kind && string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj)
        {
            return obj is AddressableAssetId other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return ((int)Kind * 397) ^ StringComparer.Ordinal.GetHashCode(Value);
            }
        }

        public static bool operator ==(AddressableAssetId left, AddressableAssetId right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(AddressableAssetId left, AddressableAssetId right)
        {
            return !left.Equals(right);
        }

        private static bool HasGuidShape(string value)
        {
            string stripped = value.Replace("-", string.Empty);
            return stripped.Length == GuidHexLength && IsHex(stripped);
        }

        private static bool IsHex(string value)
        {
            foreach (char c in value)
            {
                bool isHexDigit = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!isHexDigit)
                {
                    return false;
                }
            }

            return true;
        }

        private static void ThrowIfNullOrEmpty(string? value, string paramName)
        {
            if (value is null)
            {
                throw new ArgumentNullException(paramName);
            }

            if (value.Length == 0)
            {
                throw new ArgumentException("Value must not be empty.", paramName);
            }
        }
    }
}
