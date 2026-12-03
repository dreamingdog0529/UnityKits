using System;

namespace UnityKits.Foundation.Time
{
    // この属性を付けたクラスについて、ソースジェネレータが入れ子のチャンネル定義を補う
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class TimeChannelsAttribute : Attribute { }
}
