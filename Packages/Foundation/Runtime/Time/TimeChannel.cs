using System;

namespace UnityKits.Foundation.Time
{
    // 生成経路のハンドル。コンストラクタは internal で、生成コードは Create 経由で作る
    public readonly struct TimeChannel<TEnum> : ITimeChannel, IEquatable<TimeChannel<TEnum>>
        where TEnum : struct, Enum
    {
        internal TimeChannel(TEnum value, string name, ITimeChannel parent)
        {
            Value = value;
            Name = name;
            Parent = parent;
        }

        public TEnum Value { get; }

        public string Name { get; }

        public ITimeChannel Parent { get; }

        // 生成コード専用のファクトリ。宣言済みメンバー以外と不正な名前・親の組み合わせは作れないよう実行時に検証する
        public static TimeChannel<TEnum> Create(TEnum value, ITimeChannel parent = null)
        {
            if (!typeof(TEnum).IsDefined(typeof(TimeChannelsAttribute), false))
            {
                throw new InvalidOperationException($"{typeof(TEnum).FullName} には TimeChannels 属性が付いていません");
            }

            var name = Enum.GetName(typeof(TEnum), value);
            if (name == null)
            {
                throw new ArgumentException($"{typeof(TEnum).FullName} にメンバーとして宣言されていない値です", nameof(value));
            }

            if (parent != null)
            {
                if (!(parent is TimeChannel<TEnum>))
                {
                    throw new ArgumentException($"親は同じ enum のハンドルか null でなければなりません", nameof(parent));
                }

                for (var ancestor = parent; ancestor != null; ancestor = ancestor.Parent)
                {
                    if (ancestor is TimeChannel<TEnum> ancestorChannel && ancestorChannel.Value.Equals(value))
                    {
                        throw new InvalidOperationException($"チャンネル '{name}' の子孫を親にすることはできません");
                    }
                }
            }

            return new TimeChannel<TEnum>(value, name, parent);
        }

        public bool Equals(TimeChannel<TEnum> other) => Value.Equals(other.Value);

        public override bool Equals(object obj) => obj is TimeChannel<TEnum> other && Equals(other);

        public override int GetHashCode() => Value.GetHashCode();

        public static bool operator ==(TimeChannel<TEnum> left, TimeChannel<TEnum> right) => left.Equals(right);

        public static bool operator !=(TimeChannel<TEnum> left, TimeChannel<TEnum> right) => !left.Equals(right);

        public override string ToString() => Name ?? string.Empty;
    }
}
