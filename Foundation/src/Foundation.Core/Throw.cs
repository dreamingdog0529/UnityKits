using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Foundation
{
    /// <summary>
    /// 引数チェックのヘルパー。条件に反する引数が渡されたら例外を投げる。
    /// パラメータ名は <see cref="CallerArgumentExpressionAttribute"/> で呼び出し側の式から取る。
    /// </summary>
    [SuppressMessage(
        "Naming",
        "CA1716",
        Justification = "Throw は旧リポジトリ以来の API 名であり、予約語との衝突より一貫性を取る。"
    )]
    public static class Throw
    {
        /// <summary>参照型の引数が null なら <see cref="ArgumentNullException"/> を投げる。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentNull<TValue>(
            TValue? value,
            [CallerArgumentExpression("value")] string? paramName = null
        )
            where TValue : class
        {
            if (value is null)
            {
                throw new ArgumentNullException(paramName);
            }
        }

        /// <summary>値型の引数が null なら <see cref="ArgumentNullException"/> を投げる。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentNull<TValue>(
            TValue? value,
            [CallerArgumentExpression("value")] string? paramName = null
        )
            where TValue : struct
        {
            if (!value.HasValue)
            {
                throw new ArgumentNullException(paramName);
            }
        }

        /// <summary>
        /// 文字列の引数が null なら <see cref="ArgumentNullException"/>、
        /// 空文字列なら <see cref="ArgumentException"/> を投げる。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentNullOrEmpty(
            string? value,
            [CallerArgumentExpression("value")] string? paramName = null
        )
        {
            if (value is null)
            {
                throw new ArgumentNullException(paramName);
            }

            if (value.Length == 0)
            {
                throw new ArgumentException("Value must not be empty.", paramName);
            }
        }

        /// <summary>
        /// 文字列の引数が null なら <see cref="ArgumentNullException"/>、
        /// 空文字列または空白だけなら <see cref="ArgumentException"/> を投げる。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentNullOrWhiteSpace(
            string? value,
            [CallerArgumentExpression("value")] string? paramName = null
        )
        {
            if (value is null)
            {
                throw new ArgumentNullException(paramName);
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("Value must not be empty or white space.", paramName);
            }
        }

        /// <summary>
        /// 引数が min から max の範囲（両端を含む）の外なら
        /// <see cref="ArgumentOutOfRangeException"/> を投げる。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentOutOfRange<TValue>(
            TValue value,
            TValue min,
            TValue max,
            [CallerArgumentExpression("value")] string? paramName = null
        )
            where TValue : IComparable<TValue>
        {
            if (value.CompareTo(min) < 0 || value.CompareTo(max) > 0)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    value,
                    $"Value must be between {min} and {max}."
                );
            }
        }

        /// <summary>
        /// 列挙型の引数が定義済みの値でなければ
        /// <see cref="ArgumentOutOfRangeException"/> を投げる。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentOutOfRange<TEnum>(
            TEnum value,
            [CallerArgumentExpression("value")] string? paramName = null
        )
            where TEnum : struct, Enum
        {
            if (!Enum.IsDefined(typeof(TEnum), value))
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    value,
                    $"Value is not defined in enum '{typeof(TEnum).Name}'."
                );
            }
        }
    }
}
