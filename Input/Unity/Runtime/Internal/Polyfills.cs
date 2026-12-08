// 公開にすると外部パッケージや将来のランタイム実装と CS0433 で衝突するため、必ず internal で定義する。

#if !NET5_0_OR_GREATER
// ReSharper disable CheckNamespace
namespace System.Runtime.CompilerServices
{
    using System.ComponentModel;

    [EditorBrowsable(EditorBrowsableState.Never)]
    internal static class IsExternalInit { }
}
#endif
