using System;

namespace UnityKits.AssetLoading
{
    /// <summary>
    /// キャッシュ単位を表すアドレス（Ordinal 比較）と型の組。
    /// </summary>
    public readonly struct AssetKey : IEquatable<AssetKey>
    {
        public AssetKey(string address, Type assetType)
        {
            if (address is null)
            {
                throw new ArgumentNullException(nameof(address));
            }

            if (string.IsNullOrWhiteSpace(address))
            {
                throw new ArgumentException("Address must not be empty or whitespace.", nameof(address));
            }

            Address = address;
            AssetType = assetType ?? throw new ArgumentNullException(nameof(assetType));
        }

        public string Address { get; }

        public Type AssetType { get; }

        public bool Equals(AssetKey other)
        {
            return StringComparer.Ordinal.Equals(Address, other.Address) && AssetType == other.AssetType;
        }

        public override bool Equals(object? obj)
        {
            return obj is AssetKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var addressHash = Address is null ? 0 : StringComparer.Ordinal.GetHashCode(Address);
                var typeHash = AssetType is null ? 0 : AssetType.GetHashCode();
                return (addressHash * 397) ^ typeHash;
            }
        }

        public override string ToString()
        {
            return $"{Address} ({AssetType?.Name ?? "null"})";
        }

        public static bool operator ==(AssetKey left, AssetKey right) => left.Equals(right);

        public static bool operator !=(AssetKey left, AssetKey right) => !left.Equals(right);
    }
}
