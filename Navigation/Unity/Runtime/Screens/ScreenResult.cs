using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace UnityKits.Navigation
{
    public readonly struct ScreenResult<TResult> : IEquatable<ScreenResult<TResult>>
    {
        private readonly TResult _value;

        private ScreenResult(bool hasValue, TResult value)
        {
            HasValue = hasValue;
            _value = value;
        }

        public bool HasValue { get; }

        public TResult Value =>
            HasValue ? _value : throw new InvalidOperationException("The screen closed without a result.");

        public bool TryGetValue([MaybeNullWhen(false)] out TResult value)
        {
            if (HasValue)
            {
                value = _value;
                return true;
            }

            value = default;
            return false;
        }

        public TResult GetValueOrDefault(TResult defaultValue = default!) => HasValue ? _value : defaultValue;

        public bool Equals(ScreenResult<TResult> other) =>
            HasValue == other.HasValue && (!HasValue || EqualityComparer<TResult>.Default.Equals(_value, other._value));

        public override bool Equals(object? obj) => obj is ScreenResult<TResult> other && Equals(other);

        public override int GetHashCode() => HasValue ? HashCode.Combine(true, _value) : 0;

        public static bool operator ==(ScreenResult<TResult> left, ScreenResult<TResult> right) => left.Equals(right);

        public static bool operator !=(ScreenResult<TResult> left, ScreenResult<TResult> right) => !left.Equals(right);

        internal static ScreenResult<TResult> FromValue(TResult value) => new(true, value);

        internal static ScreenResult<TResult> None => default;
    }

    public static class ScreenResult
    {
        public static ScreenResult<TResult> FromValue<TResult>(TResult value) => ScreenResult<TResult>.FromValue(value);

        public static ScreenResult<TResult> None<TResult>() => ScreenResult<TResult>.None;
    }
}
