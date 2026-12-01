using System;
using System.Diagnostics.CodeAnalysis;

namespace Foundation.Assets
{
    /// <summary><see cref="AddressableAssetId"/> が指すものの種類。</summary>
    public enum AddressableAssetIdKind
    {
        /// <summary>アドレス文字列で指している。</summary>
        Address,

        /// <summary>アセットの GUID で指している。</summary>
        [SuppressMessage(
            "Naming",
            "CA1720",
            Justification = "Guid は Addressables のドメイン用語であり、種類の名前そのもの。"
        )]
        Guid,
    }

    /// <summary>
    /// Addressables のアセット識別子の値オブジェクト。
    /// アドレスと GUID は見た目が紛らわしい場面があるので、生成方法で種類を分け、
    /// GUID の形をした文字列はアドレスとして受け付けない。
    /// GUID はハイフンの有無や大文字小文字を吸収し、小文字・ハイフンなしへ正規化する。
    /// </summary>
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

        /// <summary>識別子の文字列。GUID の場合は正規化済み。default では空文字列。</summary>
        public string Value => _value ?? string.Empty;

        /// <summary>GUID で指しているかどうか。</summary>
        public bool IsGuid => Kind == AddressableAssetIdKind.Guid;

        /// <summary>アドレス文字列から作る。GUID の形をした文字列は例外になる。</summary>
        public static AddressableAssetId FromAddress(string address)
        {
            Throw.IfArgumentNullOrEmpty(address);

            if (HasGuidShape(address))
            {
                throw new ArgumentException(
                    "The value has the shape of a GUID. Use FromGuid so the kind stays unambiguous.",
                    nameof(address)
                );
            }

            return new AddressableAssetId(AddressableAssetIdKind.Address, address);
        }

        /// <summary>
        /// GUID 文字列から作る。32 桁の 16 進数で、ハイフンが入っていてもよい。
        /// </summary>
        [SuppressMessage(
            "Naming",
            "CA1720",
            Justification = "引数名 guid は Addressables のドメイン用語。"
        )]
        public static AddressableAssetId FromGuid(string guid)
        {
            Throw.IfArgumentNullOrEmpty(guid);

            string normalized = guid.Replace("-", string.Empty).ToLowerInvariant();
            if (normalized.Length != GuidHexLength || !IsHex(normalized))
            {
                throw new ArgumentException(
                    "Value is not a valid asset GUID (32 hexadecimal digits).",
                    nameof(guid)
                );
            }

            return new AddressableAssetId(AddressableAssetIdKind.Guid, normalized);
        }

        public override string ToString()
        {
            return Value;
        }

        public bool Equals(AddressableAssetId other)
        {
            return Kind == other.Kind
                && string.Equals(Value, other.Value, StringComparison.Ordinal);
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
                bool isHexDigit =
                    (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!isHexDigit)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
