using System;

namespace UnityKits.Foundation.Time
{
    // この属性を付けた enum から、ソースジェネレータがチャンネル定義クラスを生成する
    [AttributeUsage(AttributeTargets.Enum)]
    public sealed class TimeChannelsAttribute : Attribute { }

    // 親チャンネルを enum 定数で定義時に固定する
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class TimeChannelParentAttribute : Attribute
    {
        public TimeChannelParentAttribute(object parent)
        {
            Parent = parent;
        }

        public object Parent { get; }
    }
}
