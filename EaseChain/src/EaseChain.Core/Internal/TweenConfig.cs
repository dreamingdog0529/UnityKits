using System;

namespace UnityKits.EaseChain.Internal
{
    internal struct TweenConfig<TValue, TInterpolator>
        where TInterpolator : struct, ITweenInterpolator<TValue>
    {
        public TValue From;
        public TValue To;
        public float Duration;
        public float Delay;
        public Ease Ease;
        public Func<float, float>? CustomEase;
        public int Loops;
        public LoopMode LoopMode;
        public bool Relative;
        public bool Unscaled;
        public bool ReplacesPrevious;
        public object? ReplacementTarget;
        public int ReplacementProperty;
    }
}
