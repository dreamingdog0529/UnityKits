using System;
using System.Diagnostics.CodeAnalysis;

namespace UnityKits.SceneScope
{
    public readonly struct ScreenResult<TResult>
    {
        private readonly TResult _value;

        private ScreenResult(bool hasValue, TResult value)
        {
            HasValue = hasValue;
            _value = value;
        }

        public bool HasValue { get; }

        public TResult Value => HasValue ? _value : throw new InvalidOperationException("The screen closed without a result.");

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

        internal static ScreenResult<TResult> FromValue(TResult value) => new(true, value);

        internal static ScreenResult<TResult> None => default;
    }
}
