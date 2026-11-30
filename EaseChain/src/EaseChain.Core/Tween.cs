using System;

namespace EaseChain
{
    public static class Tween
    {
        public static TweenBuilder<float, FloatInterpolator> Create(
            float from,
            float to,
            float duration
        )
        {
            ValidateDuration(duration);
            return new TweenBuilder<float, FloatInterpolator>(from, to, duration);
        }

        public static TweenBuilder<double, DoubleInterpolator> Create(
            double from,
            double to,
            float duration
        )
        {
            ValidateDuration(duration);
            return new TweenBuilder<double, DoubleInterpolator>(from, to, duration);
        }

        public static TweenBuilder<TValue, TInterpolator> Create<TValue, TInterpolator>(
            TValue from,
            TValue to,
            float duration
        )
            where TInterpolator : struct, ITweenInterpolator<TValue>
        {
            ValidateDuration(duration);
            return new TweenBuilder<TValue, TInterpolator>(from, to, duration);
        }

        private static void ValidateDuration(float duration)
        {
            if (duration < 0f || float.IsNaN(duration) || float.IsInfinity(duration))
            {
                throw new ArgumentOutOfRangeException(nameof(duration));
            }
        }
    }
}
