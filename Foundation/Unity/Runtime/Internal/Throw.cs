using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace UnityKits.Foundation
{
    internal static class Throw
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentNull<TValue>(
            [NotNull] TValue? value,
            [CallerArgumentExpression(nameof(value))] string? paramName = null
        )
        {
            if (value is null)
            {
                throw new ArgumentNullException(paramName);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentOutOfRange(
            float value,
            float min,
            float max,
            [CallerArgumentExpression(nameof(value))] string? paramName = null
        )
        {
            if (float.IsNaN(value) || value < min || value > max)
            {
                throw new ArgumentOutOfRangeException(paramName, value, $"Value must be between {min} and {max}.");
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentNotPositiveFinite(
            float value,
            [CallerArgumentExpression(nameof(value))] string? paramName = null
        )
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
            {
                throw new ArgumentOutOfRangeException(paramName, value, "Value must be a positive finite number.");
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfObjectDisposed(bool condition, string objectName)
        {
            if (condition)
            {
                throw new ObjectDisposedException(objectName);
            }
        }
    }
}
