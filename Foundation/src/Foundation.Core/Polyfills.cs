// netstandard2.0 には無い、C# の新しい言語機能が必要とする属性などの補完。
// 旧リポジトリ（NoSurrender / Dreadnoutght）が持ち回っていた最小セットを引き継ぐ。
// この DLL を参照する netstandard2.0 向けプロジェクトでも、init アクセサ、
// required メンバー、CallerArgumentExpression が使えるようにするためのもの。

// ReSharper disable CheckNamespace
namespace System.Runtime.CompilerServices
{
    using System;
    using System.ComponentModel;

    /// <summary>init アクセサとレコードのためにコンパイラが必要とする型。</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static class IsExternalInit { }

    /// <summary>引数の式テキストを呼び出し側で補完するためにコンパイラが必要とする属性。</summary>
    [AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class CallerArgumentExpressionAttribute : Attribute
    {
        public CallerArgumentExpressionAttribute(string parameterName)
        {
            ParameterName = parameterName;
        }

        public string ParameterName { get; }
    }

    /// <summary>required メンバーのためにコンパイラが必要とする属性。</summary>
    [AttributeUsage(
        AttributeTargets.Class
            | AttributeTargets.Struct
            | AttributeTargets.Field
            | AttributeTargets.Property,
        AllowMultiple = false,
        Inherited = false
    )]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class RequiredMemberAttribute : Attribute { }

    /// <summary>required メンバーなどの言語機能の要否を表すためにコンパイラが必要とする属性。</summary>
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class CompilerFeatureRequiredAttribute : Attribute
    {
        public const string RefStructs = nameof(RefStructs);
        public const string RequiredMembers = nameof(RequiredMembers);

        public CompilerFeatureRequiredAttribute(string featureName)
        {
            FeatureName = featureName;
        }

        public string FeatureName { get; }

        public bool IsOptional { get; init; }
    }
}

// ReSharper disable CheckNamespace
namespace System.Diagnostics.CodeAnalysis
{
    using System;
    using System.ComponentModel;

    /// <summary>required メンバーをすべて設定するコンストラクタに付ける属性。</summary>
    [AttributeUsage(AttributeTargets.Constructor, AllowMultiple = false, Inherited = false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class SetsRequiredMembersAttribute : Attribute { }
}
