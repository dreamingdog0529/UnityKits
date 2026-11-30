using System;

namespace UnityKits.Time
{

    /// <summary>
    /// 時間の流れを個別に調整できるチャンネル（カテゴリ）の識別子。
    /// 名前を包んだだけの開いた型で、チャンネルは全部アプリ側が決める。
    /// パッケージ側に定義済みのチャンネルはない。
    /// </summary>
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

        public bool Equals(TimeChannel other) =>
            string.Equals(Name, other.Name, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is TimeChannel other && Equals(other);

        public override int GetHashCode() => Name?.GetHashCode() ?? 0;

        public static bool operator ==(TimeChannel left, TimeChannel right) => left.Equals(right);

        public static bool operator !=(TimeChannel left, TimeChannel right) => !left.Equals(right);

        public override string ToString() => Name ?? string.Empty;
    }
}
