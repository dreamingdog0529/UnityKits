namespace UnityKits.EaseChain
{
    public interface ITweenInterpolator<TValue>
    {
        TValue Zero { get; }
        TValue Lerp(TValue from, TValue to, float t);
        TValue Add(TValue current, TValue delta);
    }

    public struct FloatInterpolator : ITweenInterpolator<float>
    {
        public float Zero => 0f;

        public float Lerp(float from, float to, float t) => from + (to - from) * t;

        public float Add(float current, float delta) => current + delta;
    }

    public struct DoubleInterpolator : ITweenInterpolator<double>
    {
        public double Zero => 0.0;

        public double Lerp(double from, double to, float t) => from + (to - from) * t;

        public double Add(double current, double delta) => current + delta;
    }
}
