using System;
using UnityKits.EaseChain.Internal;

namespace UnityKits.EaseChain
{
    public enum LoopMode
    {
        Restart,
        PingPong,
    }

    public struct TweenBuilder<TValue, TInterpolator>
        where TInterpolator : struct, ITweenInterpolator<TValue>
    {
        private TweenSettings<TValue> _settings;

        internal TweenBuilder(TValue from, TValue to, float duration)
        {
            _settings = new TweenSettings<TValue>(from, to, duration, relative: false);
        }

        internal TweenBuilder(in TweenSettings<TValue> settings)
        {
            _settings = settings;
        }

        public TweenBuilder<TValue, TInterpolator> SetEase(Ease ease)
        {
            _settings.SetEase(ease);
            return this;
        }

        public TweenBuilder<TValue, TInterpolator> SetEase(Func<float, float> customEase)
        {
            _settings.SetCustomEase(customEase);
            return this;
        }

        public TweenBuilder<TValue, TInterpolator> SetDelay(float delay)
        {
            _settings.SetDelay(delay);
            return this;
        }

        public TweenBuilder<TValue, TInterpolator> SetLoops(int loops, LoopMode loopMode = LoopMode.Restart)
        {
            _settings.SetLoops(loops, loopMode);
            return this;
        }

        public TweenBuilder<TValue, TInterpolator> ReplacePrevious(object target, int property)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }
            _settings.ReplacesPrevious = true;
            _settings.ReplacementTarget = target;
            _settings.ReplacementProperty = property;
            return this;
        }

        public TweenBuilder<TValue, TInterpolator> SetUnscaledTime(bool unscaled = true)
        {
            _settings.Unscaled = unscaled;
            return this;
        }

        public TweenHandle Start<TState>(TState state, TweenUpdateCallback<TValue, TState> onUpdate)
        {
            return _settings.Start<TInterpolator, TState>(state, onUpdate);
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
