// netstandard2.1 には無い init アクセサ用のコンパイラ補完。

// ReSharper disable CheckNamespace
namespace System.Runtime.CompilerServices
{
    using System.ComponentModel;

    [EditorBrowsable(EditorBrowsableState.Never)]
    internal static class IsExternalInit { }
}
