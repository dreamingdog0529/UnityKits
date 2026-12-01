using System;

namespace EaseChain
{
    public static class Easing
    {
        private const float BackC1 = 1.70158f;
        private const float BackC3 = BackC1 + 1f;
        private const float BackC2 = BackC1 * 1.525f;

        public static float Evaluate(Ease ease, float t)
        {
            if (t < 0f)
                t = 0f;
            else if (t > 1f)
                t = 1f;

            switch (ease)
            {
                case Ease.Linear:
                    return t;
                case Ease.InSine:
                    return InSine(t);
                case Ease.OutSine:
                    return OutSine(t);
                case Ease.InOutSine:
                    return InOutSine(t);
                case Ease.InQuad:
                    return InQuad(t);
                case Ease.OutQuad:
                    return OutQuad(t);
                case Ease.InOutQuad:
                    return InOutQuad(t);
                case Ease.InCubic:
                    return InCubic(t);
                case Ease.OutCubic:
                    return OutCubic(t);
                case Ease.InOutCubic:
                    return InOutCubic(t);
                case Ease.InQuart:
                    return InQuart(t);
                case Ease.OutQuart:
                    return OutQuart(t);
                case Ease.InOutQuart:
                    return InOutQuart(t);
                case Ease.InQuint:
                    return InQuint(t);
                case Ease.OutQuint:
                    return OutQuint(t);
                case Ease.InOutQuint:
                    return InOutQuint(t);
                case Ease.InExpo:
                    return InExpo(t);
                case Ease.OutExpo:
                    return OutExpo(t);
                case Ease.InOutExpo:
                    return InOutExpo(t);
                case Ease.InCirc:
                    return InCirc(t);
                case Ease.OutCirc:
                    return OutCirc(t);
                case Ease.InOutCirc:
                    return InOutCirc(t);
                case Ease.InBack:
                    return InBack(t);
                case Ease.OutBack:
                    return OutBack(t);
                case Ease.InOutBack:
                    return InOutBack(t);
                case Ease.InElastic:
                    return InElastic(t);
                case Ease.OutElastic:
                    return OutElastic(t);
                case Ease.InOutElastic:
                    return InOutElastic(t);
                case Ease.InBounce:
                    return InBounce(t);
                case Ease.OutBounce:
                    return OutBounce(t);
                case Ease.InOutBounce:
                    return InOutBounce(t);
                default:
                    return t;
            }
        }

        private static float InSine(float t) => 1f - (float)Math.Cos(t * Math.PI / 2.0);

        private static float OutSine(float t) => (float)Math.Sin(t * Math.PI / 2.0);

        private static float InOutSine(float t) => -((float)Math.Cos(Math.PI * t) - 1f) / 2f;

        private static float InQuad(float t) => t * t;

        private static float OutQuad(float t) => 1f - (1f - t) * (1f - t);

        private static float InOutQuad(float t) =>
            t < 0.5f ? 2f * t * t : 1f - (float)Math.Pow(-2.0 * t + 2.0, 2.0) / 2f;

        private static float InCubic(float t) => t * t * t;

        private static float OutCubic(float t) => 1f - (1f - t) * (1f - t) * (1f - t);

        private static float InOutCubic(float t) =>
            t < 0.5f ? 4f * t * t * t : 1f - (float)Math.Pow(-2.0 * t + 2.0, 3.0) / 2f;

        private static float InQuart(float t) => t * t * t * t;

        private static float OutQuart(float t) => 1f - (float)Math.Pow(1f - t, 4.0);

        private static float InOutQuart(float t) =>
            t < 0.5f ? 8f * t * t * t * t : 1f - (float)Math.Pow(-2.0 * t + 2.0, 4.0) / 2f;

        private static float InQuint(float t) => t * t * t * t * t;

        private static float OutQuint(float t) => 1f - (float)Math.Pow(1f - t, 5.0);

        private static float InOutQuint(float t) =>
            t < 0.5f ? 16f * t * t * t * t * t : 1f - (float)Math.Pow(-2.0 * t + 2.0, 5.0) / 2f;

        private static float InExpo(float t) =>
            t == 0f ? 0f : (float)Math.Pow(2.0, 10.0 * t - 10.0);

        private static float OutExpo(float t) =>
            t == 1f ? 1f : 1f - (float)Math.Pow(2.0, -10.0 * t);

        private static float InOutExpo(float t)
        {
            if (t == 0f)
                return 0f;
            if (t == 1f)
                return 1f;
            return t < 0.5f
                ? (float)Math.Pow(2.0, 20.0 * t - 10.0) / 2f
                : (2f - (float)Math.Pow(2.0, -20.0 * t + 10.0)) / 2f;
        }

        private static float InCirc(float t) => 1f - (float)Math.Sqrt(1.0 - t * t);

        private static float OutCirc(float t) => (float)Math.Sqrt(1.0 - (t - 1f) * (t - 1f));

        private static float InOutCirc(float t)
        {
            return t < 0.5f
                ? (1f - (float)Math.Sqrt(1.0 - Math.Pow(2.0 * t, 2.0))) / 2f
                : ((float)Math.Sqrt(1.0 - Math.Pow(-2.0 * t + 2.0, 2.0)) + 1f) / 2f;
        }

        private static float InBack(float t) => BackC3 * t * t * t - BackC1 * t * t;

        private static float OutBack(float t) =>
            1f + BackC3 * (float)Math.Pow(t - 1f, 3.0) + BackC1 * (float)Math.Pow(t - 1f, 2.0);

        private static float InOutBack(float t)
        {
            return t < 0.5f
                ? (float)(Math.Pow(2.0 * t, 2.0) * ((BackC2 + 1f) * 2.0 * t - BackC2)) / 2f
                : (float)(
                    Math.Pow(2.0 * t - 2.0, 2.0) * ((BackC2 + 1f) * (2.0 * t - 2.0) + BackC2) + 2.0
                ) / 2f;
        }

        private static float InElastic(float t)
        {
            if (t == 0f)
                return 0f;
            if (t == 1f)
                return 1f;
            return -(float)(
                Math.Pow(2.0, 10.0 * t - 10.0)
                * Math.Sin((10.0 * t - 10.75) * (2.0 * Math.PI / 3.0))
            );
        }

        private static float OutElastic(float t)
        {
            if (t == 0f)
                return 0f;
            if (t == 1f)
                return 1f;
            return (float)(
                    Math.Pow(2.0, -10.0 * t) * Math.Sin((10.0 * t - 0.75) * (2.0 * Math.PI / 3.0))
                ) + 1f;
        }

        private static float InOutElastic(float t)
        {
            const double c = 2.0 * Math.PI / 4.5;
            if (t == 0f)
                return 0f;
            if (t == 1f)
                return 1f;
            return t < 0.5f
                ? -(float)(Math.Pow(2.0, 20.0 * t - 10.0) * Math.Sin((20.0 * t - 11.125) * c)) / 2f
                : (float)(Math.Pow(2.0, -20.0 * t + 10.0) * Math.Sin((20.0 * t - 11.125) * c)) / 2f
                    + 1f;
        }

        private static float InBounce(float t) => 1f - OutBounce(1f - t);

        private static float OutBounce(float t)
        {
            const float n1 = 7.5625f;
            const float d1 = 2.75f;
            if (t < 1f / d1)
                return n1 * t * t;
            if (t < 2f / d1)
            {
                float u = t - 1.5f / d1;
                return n1 * u * u + 0.75f;
            }
            if (t < 2.5f / d1)
            {
                float u = t - 2.25f / d1;
                return n1 * u * u + 0.9375f;
            }
            float v = t - 2.625f / d1;
            return n1 * v * v + 0.984375f;
        }

        private static float InOutBounce(float t)
        {
            return t < 0.5f
                ? (1f - OutBounce(1f - 2f * t)) / 2f
                : (1f + OutBounce(2f * t - 1f)) / 2f;
        }
    }
}
