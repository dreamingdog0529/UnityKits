using System;

namespace UnityKits.Foundation.Time
{
    // 手書き経路のハンドル。定義クラスの中でのみ new する
    public sealed class DefinedTimeChannel : ITimeChannel
    {
        public DefinedTimeChannel(string name, ITimeChannel parent = null)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("チャンネル名は空にできません", nameof(name));
            }

            Name = name;
            Parent = parent;
        }

        public string Name { get; }

        public ITimeChannel Parent { get; }
    }
}
