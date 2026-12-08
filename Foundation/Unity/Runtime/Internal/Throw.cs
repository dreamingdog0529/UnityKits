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
                throw ThrowArgumentNull(paramName);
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
                ThrowArgumentNotPositiveFinite(value, paramName);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfArgumentNaN(
            float value,
            [CallerArgumentExpression(nameof(value))] string? paramName = null
        )
        {
            if (float.IsNaN(value))
            {
                ThrowArgumentNaN(value, paramName);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IfObjectDisposed(bool condition, string objectName)
        {
            if (condition)
            {
                ThrowObjectDisposed(objectName);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Exception ThrowArgumentNull(string? paramName)
        {
            throw new ArgumentNullException(paramName);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowArgumentNotPositiveFinite(float value, string? paramName)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Value must be a positive finite number.");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowArgumentNaN(float value, string? paramName)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Progress value must not be NaN.");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowObjectDisposed(string objectName)
        {
            throw new ObjectDisposedException(objectName);
        }
    }
}
