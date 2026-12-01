using System;
using EaseChain.Internal;

namespace EaseChain
{
    public enum LoopType
    {
        Restart,
        Yoyo,
    }

    public struct TweenBuilder<TValue, TInterpolator>
        where TInterpolator : struct, ITweenInterpolator<TValue>
    {
        internal TweenBuilder(TValue from, TValue to, float duration)
        {
            From = from;
            To = to;
            Duration = duration;
            EaseValue = Ease.Linear;
            CustomEase = null;
            Delay = 0f;
            Loops = 1;
            LoopTypeValue = LoopType.Restart;
            Relative = false;
            HasConflictKey = false;
            ConflictTarget = null;
            ConflictProperty = 0;
            Unscaled = false;
        }

        internal TValue From { get; }
        internal TValue To { get; }
        internal float Duration { get; }
        internal Ease EaseValue { get; private set; }
        internal Func<float, float> CustomEase { get; private set; }
        internal float Delay { get; private set; }
        internal int Loops { get; private set; }
        internal LoopType LoopTypeValue { get; private set; }
        internal bool Relative { get; private set; }
        internal bool HasConflictKey { get; private set; }
        internal object ConflictTarget { get; private set; }
        internal int ConflictProperty { get; private set; }
        internal bool Unscaled { get; private set; }

        public TweenBuilder<TValue, TInterpolator> SetEase(Ease ease)
        {
            EaseValue = ease;
            CustomEase = null;
            return this;
        }

        public TweenBuilder<TValue, TInterpolator> SetEase(Func<float, float> customEase)
        {
            CustomEase = customEase ?? throw new ArgumentNullException(nameof(customEase));
            return this;
        }

        public TweenBuilder<TValue, TInterpolator> SetDelay(float delay)
        {
            if (float.IsNaN(delay) || float.IsInfinity(delay))
            {
                throw new ArgumentOutOfRangeException(nameof(delay));
            }
            Delay = delay < 0f ? 0f : delay;
            return this;
        }

        public TweenBuilder<TValue, TInterpolator> SetLoops(
            int loops,
            LoopType loopType = LoopType.Restart
        )
        {
            if (loops == 0 || loops < -1)
            {
                throw new ArgumentOutOfRangeException(nameof(loops));
            }
            Loops = loops;
            LoopTypeValue = loopType;
            return this;
        }

        public TweenBuilder<TValue, TInterpolator> SetRelative(bool relative = true)
        {
            Relative = relative;
            return this;
        }

        public TweenBuilder<TValue, TInterpolator> SetConflictKey(object target, int property)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }
            HasConflictKey = true;
            ConflictTarget = target;
            ConflictProperty = property;
            return this;
        }

        public TweenBuilder<TValue, TInterpolator> SetUnscaledTime(bool unscaled = true)
        {
            Unscaled = unscaled;
            return this;
        }

        public TweenHandle Start<TState>(TState state, TweenUpdateCallback<TValue, TState> onUpdate)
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
                LoopType = LoopTypeValue,
                Relative = Relative,
                Unscaled = Unscaled,
                HasConflictKey = HasConflictKey,
                ConflictTarget = ConflictTarget,
                ConflictProperty = ConflictProperty,
            };
            TweenHandle handle = PoolHolder<TValue, TInterpolator, TState>.Instance.Start(
                in config,
                state,
                onUpdate
            );
            if (HasConflictKey && !Relative)
            {
                try
                {
                    ConflictRegistry.Claim(handle, ConflictTarget, ConflictProperty);
                }
                catch
                {
                    IPoolOps ops = PoolRegistry.GetOps(handle.PoolId);
                    if (ops != null)
                    {
                        ops.Abandon(handle.SlotId, handle.Generation);
                    }
                    throw;
                }
            }
            return handle;
        }

        public TweenHandle Start(Action<TValue> onUpdate)
        {
            if (onUpdate == null)
            {
                throw new ArgumentNullException(nameof(onUpdate));
            }
            return Start(onUpdate, (value, action) => action(value));
        }
    }
}
