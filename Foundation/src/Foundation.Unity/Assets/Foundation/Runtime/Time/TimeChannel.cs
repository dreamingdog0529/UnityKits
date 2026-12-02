using System;

namespace UnityKits.Foundation.Time
{
    // パッケージ側に定義済みのチャンネルはない。チャンネルは全部アプリ側が決める
    public readonly struct TimeChannel : IEquatable<TimeChannel>
    {
        public TimeChannel(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("チャンネル名は空にできません", nameof(name));
            }

            Name = name;
        }

        public string Name { get; }

        public static implicit operator TimeChannel(string name) => new(name);

        public bool Equals(TimeChannel other) => string.Equals(Name, other.Name, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is TimeChannel other && Equals(other);

        public override int GetHashCode() => Name?.GetHashCode() ?? 0;

        public static bool operator ==(TimeChannel left, TimeChannel right) => left.Equals(right);

        public static bool operator !=(TimeChannel left, TimeChannel right) => !left.Equals(right);

        public override string ToString() => Name ?? string.Empty;
    }
}
