using System;
using System.Runtime.CompilerServices;

namespace UnityKits.Foundation
{
    public static class Throw
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentNull<TValue>(TValue? value, [CallerArgumentExpression("value")] string? paramName = null)
            where TValue : class
        {
            if (value is null)
            {
                throw new ArgumentNullException(paramName);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentNull<TValue>(TValue? value, [CallerArgumentExpression("value")] string? paramName = null)
            where TValue : struct
        {
            if (!value.HasValue)
            {
                throw new ArgumentNullException(paramName);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentNullOrEmpty(string? value, [CallerArgumentExpression("value")] string? paramName = null)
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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentNullOrWhiteSpace(string? value, [CallerArgumentExpression("value")] string? paramName = null)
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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentOutOfRange<TValue>(TValue value, TValue min, TValue max, [CallerArgumentExpression("value")] string? paramName = null)
            where TValue : IComparable<TValue>
        {
            if (value.CompareTo(min) < 0 || value.CompareTo(max) > 0)
            {
                throw new ArgumentOutOfRangeException(paramName, value, $"Value must be between {min} and {max}.");
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentOutOfRange<TEnum>(TEnum value, [CallerArgumentExpression("value")] string? paramName = null)
            where TEnum : struct, Enum
        {
            if (!Enum.IsDefined(typeof(TEnum), value))
            {
                throw new ArgumentOutOfRangeException(paramName, value, $"Value is not defined in enum '{typeof(TEnum).Name}'.");
            }
        }
    }
}
