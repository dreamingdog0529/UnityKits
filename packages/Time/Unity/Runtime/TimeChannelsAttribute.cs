using System;

namespace UnityKits.Time
{
    /// <summary>
    /// チャネル階層定義の <c>partial</c> クラスに付与し、ソースジェネレータによるコード生成対象であることを示す属性。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
    public sealed class TimeChannelsAttribute : Attribute { }
}
