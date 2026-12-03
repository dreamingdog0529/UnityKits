using System;

namespace UnityKits.EaseChain.Internal
{
    internal struct TweenSettings<TValue>
    {
        public TValue From;
        public TValue To;
        public float Duration;
        public Ease EaseValue;
        public Func<float, float>? CustomEase;
        public float Delay;
        public int Loops;
        public LoopMode LoopModeValue;
        public bool Relative;
        public bool ReplacesPrevious;
        public object? ReplacementTarget;
        public int ReplacementProperty;
        public bool Unscaled;

        public TweenSettings(TValue from, TValue to, float duration, bool relative)
        {
            From = from;
            To = to;
            Duration = duration;
            EaseValue = Ease.Linear;
            CustomEase = null;
            Delay = 0f;
            Loops = 1;
            LoopModeValue = LoopMode.Restart;
            Relative = relative;
            ReplacesPrevious = false;
            ReplacementTarget = null;
            ReplacementProperty = 0;
            Unscaled = false;
        }

        public void SetEase(Ease ease)
        {
            EaseValue = ease;
            CustomEase = null;
        }

        public void SetCustomEase(Func<float, float> customEase)
        {
            CustomEase = customEase ?? throw new ArgumentNullException(nameof(customEase));
        }

        public void SetDelay(float delay)
        {
            if (float.IsNaN(delay) || float.IsInfinity(delay))
            {
                throw new ArgumentOutOfRangeException(nameof(delay));
            }
            Delay = delay < 0f ? 0f : delay;
        }

        public void SetLoops(int loops, LoopMode loopMode)
        {
            if (loops == 0 || loops < -1)
            {
                throw new ArgumentOutOfRangeException(nameof(loops));
            }
            Loops = loops;
            LoopModeValue = loopMode;
        }

        public TweenHandle Start<TInterpolator, TState>(TState state, TweenUpdateCallback<TValue, TState> onUpdate)
            where TInterpolator : struct, ITweenInterpolator<TValue>
        {
            if (onUpdate == null)
            {
                throw new ArgumentNullException(nameof(onUpdate));
            }
            var config = new TweenConfig<TValue, TInterpolator>
            {
                From = From,
                To = To,
                Duration = Duration,
                Delay = Delay,
                Ease = EaseValue,
                CustomEase = CustomEase,
                Loops = Loops,
                LoopMode = LoopModeValue,
                Relative = Relative,
                Unscaled = Unscaled,
                ReplacesPrevious = ReplacesPrevious,
                ReplacementTarget = ReplacementTarget,
                ReplacementProperty = ReplacementProperty,
            };
            TweenHandle handle = PoolHolder<TValue, TInterpolator, TState>.Instance.Start(in config, state, onUpdate);
            if (ReplacesPrevious)
            {
                try
                {
                    ReplacementRegistry.Claim(handle, ReplacementTarget, ReplacementProperty);
                }
                catch
                {
                    handle.Ops.Abandon(handle);
                    throw;
                }
            }
            return handle;
        }
    }
}
