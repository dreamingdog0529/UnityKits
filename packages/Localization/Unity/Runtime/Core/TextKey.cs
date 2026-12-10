using System;

namespace UnityKits.Localization
{
    public readonly struct TextKey : IEquatable<TextKey>
    {
        public static readonly TextKey Empty = default;

        private readonly string? _tableId;
        private readonly string? _key;

        public TextKey(string tableId, string key)
        {
            if (string.IsNullOrWhiteSpace(tableId))
            {
                throw new ArgumentException("Table ID must not be null or whitespace.", nameof(tableId));
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("Key must not be null or whitespace.", nameof(key));
            }

            _tableId = tableId;
            _key = key;
        }

        public string TableId => _tableId ?? string.Empty;

        public string Key => _key ?? string.Empty;

        public bool IsEmpty => string.IsNullOrEmpty(_tableId) || string.IsNullOrEmpty(_key);

        public bool Equals(TextKey other)
        {
            return string.Equals(TableId, other.TableId, StringComparison.Ordinal)
                && string.Equals(Key, other.Key, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj)
        {
            return obj is TextKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(
                StringComparer.Ordinal.GetHashCode(TableId),
                StringComparer.Ordinal.GetHashCode(Key)
            );
        }

        public override string ToString()
        {
            return IsEmpty ? string.Empty : $"{TableId}.{Key}";
        }

        public static bool operator ==(TextKey left, TextKey right) => left.Equals(right);

        public static bool operator !=(TextKey left, TextKey right) => !left.Equals(right);
    }
}
