// 公開にすると外部パッケージや将来のランタイム実装と CS0433 で衝突するため、必ず internal で定義する。

#if !NET5_0_OR_GREATER
namespace System.Runtime.CompilerServices
{
    using System.ComponentModel;

    [EditorBrowsable(EditorBrowsableState.Never)]
    internal static class IsExternalInit { }
}
#endif

#if !NETCOREAPP3_0_OR_GREATER && !NET5_0_OR_GREATER
namespace System.Runtime.CompilerServices
{
    using System;
    using System.ComponentModel;

    [AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    internal sealed class CallerArgumentExpressionAttribute : Attribute
    {
        public CallerArgumentExpressionAttribute(string parameterName)
        {
            ParameterName = parameterName;
        }

        public string ParameterName { get; }
    }
}
#endif
