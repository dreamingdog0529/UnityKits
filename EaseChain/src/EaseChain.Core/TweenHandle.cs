using System;
using UnityKits.EaseChain.Internal;

namespace UnityKits.EaseChain
{
    public enum TweenFinish
    {
        None,
        Completed,
        Cancelled,
    }

    public readonly struct TweenFinishInfo
    {
        public TweenFinishInfo(TweenHandle handle, TweenFinish finish, float progress)
        {
            Handle = handle;
            Finish = finish;
            Progress = progress;
        }

        public TweenHandle Handle { get; }
        public TweenFinish Finish { get; }
        public float Progress { get; }
    }

    public sealed class TweenHandle
    {
        private readonly IPoolOps _ops;
        private readonly int _slotId;

        internal TweenHandle(IPoolOps ops, int slotId)
        {
            _ops = ops;
            _slotId = slotId;
        }

        internal IPoolOps Ops => _ops;

        internal int SlotId => _slotId;

        public bool IsAlive => _ops.IsAlive(this);

        public float Progress => _ops.GetProgress(this);

        public TweenFinish Finish => _ops.GetFinish(this);

        public void Cancel()
        {
            _ops.Cancel(this);
        }

        public void Complete()
        {
            _ops.Complete(this);
        }

        public TweenHandle OnComplete<TState>(TState state, TweenCallback<TState> callback)
        {
            if (callback == null)
            {
                throw new ArgumentNullException(nameof(callback));
            }
            _ops.AddCompleteCallback(this, callback, state, CallbackInvoker<TState>.Invoke);
            return this;
        }

        public TweenHandle OnCancel<TState>(TState state, TweenCallback<TState> callback)
        {
            if (callback == null)
            {
                throw new ArgumentNullException(nameof(callback));
            }
            _ops.AddCancelCallback(this, callback, state, CallbackInvoker<TState>.Invoke);
            return this;
        }

        private static class CallbackInvoker<TCallbackState>
        {
            public static void Invoke(Delegate callback, object? state)
            {
                ((TweenCallback<TCallbackState>)callback)((TCallbackState)state!);
            }
        }
    }
}
