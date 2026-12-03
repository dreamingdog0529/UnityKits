using System;
using System.Collections.Generic;

namespace UnityKits.EaseChain.Internal
{
    internal struct TweenCallbackEntry
    {
        public Delegate Callback;
        public object? State;
        public Action<Delegate, object?> Invoker;
    }

    internal struct TweenSlot<TValue, TInterpolator, TState>
        where TInterpolator : struct, ITweenInterpolator<TValue>
    {
        public bool Active;
        public TweenHandle? Handle;
        public TweenHandle? LastFinishedHandle;
        public TweenFinish LastFinish;
        public float LastFinishProgress;
        public TweenFinish PendingFinish;
        public int BirthPass;

        public TValue From;
        public TValue To;
        public TInterpolator Interpolator;
        public float Duration;
        public float DelayRemaining;
        public float Elapsed;
        public int LoopsTotal;
        public int IterationIndex;
        public LoopMode LoopMode;
        public bool Relative;
        public bool Unscaled;
        public Ease Ease;
        public Func<float, float>? CustomEase;
        public bool ReplacesPrevious;
        public object? ReplacementTarget;
        public int ReplacementProperty;

        public TState State;
        public TweenUpdateCallback<TValue, TState>? OnUpdate;
        public List<TweenCallbackEntry>? CompleteCallbacks;
        public List<TweenCallbackEntry>? CancelCallbacks;
    }
}
