// Unity の C# 9 コンパイラで init 専用セッターやレコードを使うために必要なポリフィルを置く。netstandard2.1 にはこの型が定義されていないため
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}
