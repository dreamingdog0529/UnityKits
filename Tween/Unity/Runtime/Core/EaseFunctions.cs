using System;
using System.Runtime.CompilerServices;

namespace UnityKits.Tween
{
    public static class EaseFunctions
    {
        private const float Pi = 3.14159265358979323846f;
        private const float HalfPi = Pi * 0.5f;
        private const float BackC1 = 1.70158f;
        private const float BackC2 = BackC1 * 1.525f;
        private const float BackC3 = BackC1 + 1f;
        private const float ElasticC4 = (2f * Pi) / 3f;
        private const float ElasticC5 = (2f * Pi) / 4.5f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Evaluate(Ease ease, float t)
        {
            if (float.IsNaN(t) || t <= 0f)
            {
                return 0f;
            }

            if (t >= 1f)
            {
                return 1f;
            }

            return ease switch
            {
                Ease.Linear => t,
                Ease.InQuad => t * t,
                Ease.OutQuad => 1f - (1f - t) * (1f - t),
                Ease.InOutQuad => t < 0.5f ? 2f * t * t : 1f - Square(-2f * t + 2f) * 0.5f,
                Ease.InCubic => t * t * t,
                Ease.OutCubic => 1f - Cube(1f - t),
                Ease.InOutCubic => t < 0.5f ? 4f * t * t * t : 1f - Cube(-2f * t + 2f) * 0.5f,
                Ease.InQuart => t * t * t * t,
                Ease.OutQuart => 1f - Pow4(1f - t),
                Ease.InOutQuart => t < 0.5f ? 8f * t * t * t * t : 1f - Pow4(-2f * t + 2f) * 0.5f,
                Ease.InQuint => t * t * t * t * t,
                Ease.OutQuint => 1f - Pow5(1f - t),
                Ease.InOutQuint => t < 0.5f ? 16f * t * t * t * t * t : 1f - Pow5(-2f * t + 2f) * 0.5f,
                Ease.InSine => 1f - MathF.Cos(t * HalfPi),
                Ease.OutSine => MathF.Sin(t * HalfPi),
                Ease.InOutSine => -(MathF.Cos(Pi * t) - 1f) * 0.5f,
                Ease.InExpo => MathF.Pow(2f, 10f * t - 10f),
                Ease.OutExpo => 1f - MathF.Pow(2f, -10f * t),
                Ease.InOutExpo => t < 0.5f
                    ? MathF.Pow(2f, 20f * t - 10f) * 0.5f
                    : (2f - MathF.Pow(2f, -20f * t + 10f)) * 0.5f,
                Ease.InCirc => 1f - MathF.Sqrt(1f - t * t),
                Ease.OutCirc => MathF.Sqrt(1f - Square(t - 1f)),
                Ease.InOutCirc => t < 0.5f
                    ? (1f - MathF.Sqrt(1f - Square(2f * t))) * 0.5f
                    : (MathF.Sqrt(1f - Square(-2f * t + 2f)) + 1f) * 0.5f,
                Ease.InBack => BackC3 * t * t * t - BackC1 * t * t,
                Ease.OutBack => 1f + BackC3 * Cube(t - 1f) + BackC1 * Square(t - 1f),
                Ease.InOutBack => t < 0.5f
                    ? (Square(2f * t) * ((BackC2 + 1f) * 2f * t - BackC2)) * 0.5f
                    : (Square(2f * t - 2f) * ((BackC2 + 1f) * (t * 2f - 2f) + BackC2) + 2f) * 0.5f,
                Ease.InElastic => -MathF.Pow(2f, 10f * t - 10f) * MathF.Sin((t * 10f - 10.75f) * ElasticC4),
                Ease.OutElastic => MathF.Pow(2f, -10f * t) * MathF.Sin((t * 10f - 0.75f) * ElasticC4) + 1f,
                Ease.InOutElastic => t < 0.5f
                    ? -(MathF.Pow(2f, 20f * t - 10f) * MathF.Sin((20f * t - 11.125f) * ElasticC5)) * 0.5f
                    : (MathF.Pow(2f, -20f * t + 10f) * MathF.Sin((20f * t - 11.125f) * ElasticC5)) * 0.5f + 1f,
                Ease.InBounce => 1f - OutBounce(1f - t),
                Ease.OutBounce => OutBounce(t),
                Ease.InOutBounce => t < 0.5f
                    ? (1f - OutBounce(1f - 2f * t)) * 0.5f
                    : (1f + OutBounce(2f * t - 1f)) * 0.5f,
                _ => t,
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float Square(float x) => x * x;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float Cube(float x) => x * x * x;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float Pow4(float x)
        {
            var x2 = x * x;
            return x2 * x2;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float Pow5(float x)
        {
            var x2 = x * x;
            return x2 * x2 * x;
        }

        private static float OutBounce(float x)
        {
            const float n1 = 7.5625f;
            const float d1 = 2.75f;

            if (x < 1f / d1)
            {
                return n1 * x * x;
            }

            if (x < 2f / d1)
            {
                x -= 1.5f / d1;
                return n1 * x * x + 0.75f;
            }

            if (x < 2.5f / d1)
            {
                x -= 2.25f / d1;
                return n1 * x * x + 0.9375f;
            }

            x -= 2.625f / d1;
            return n1 * x * x + 0.984375f;
        }
    }
}
