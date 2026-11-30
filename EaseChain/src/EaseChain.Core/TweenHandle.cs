using System;
using EaseChain.Internal;

namespace EaseChain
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

    public readonly struct TweenHandle : IEquatable<TweenHandle>
    {
        internal TweenHandle(int poolId, int slotId, int generation)
        {
            PoolId = poolId;
            SlotId = slotId;
            Generation = generation;
        }

        internal int PoolId { get; }
        internal int SlotId { get; }
        internal int Generation { get; }

        public bool IsAlive
        {
            get
            {
                IPoolOps ops = PoolRegistry.GetOps(PoolId);
                return ops != null && ops.IsAlive(SlotId, Generation);
            }
        }

        public float Progress
        {
            get
            {
                IPoolOps ops = PoolRegistry.GetOps(PoolId);
                return ops != null ? ops.GetProgress(SlotId, Generation) : 0f;
            }
        }

        public TweenFinish Finish
        {
            get
            {
                IPoolOps ops = PoolRegistry.GetOps(PoolId);
                return ops != null ? ops.GetFinish(SlotId, Generation) : TweenFinish.None;
            }
        }

        public void Cancel()
        {
            IPoolOps ops = PoolRegistry.GetOps(PoolId);
            if (ops != null)
            {
                ops.Cancel(SlotId, Generation);
            }
        }

        public void Complete()
        {
            IPoolOps ops = PoolRegistry.GetOps(PoolId);
            if (ops != null)
            {
                ops.Complete(SlotId, Generation);
            }
        }

        public TweenHandle OnComplete<TState>(TState state, TweenCallback<TState> callback)
        {
            if (callback == null)
            {
                throw new ArgumentNullException(nameof(callback));
            }
            IPoolOps ops = PoolRegistry.GetOps(PoolId);
            if (ops != null)
            {
                ops.AddCompleteCallback(
                    SlotId,
                    Generation,
                    callback,
                    state,
                    CallbackInvoker<TState>.Invoke
                );
            }
            return this;
        }

        public TweenHandle OnCancel<TState>(TState state, TweenCallback<TState> callback)
        {
            if (callback == null)
            {
                throw new ArgumentNullException(nameof(callback));
            }
            IPoolOps ops = PoolRegistry.GetOps(PoolId);
            if (ops != null)
            {
                ops.AddCancelCallback(
                    SlotId,
                    Generation,
                    callback,
                    state,
                    CallbackInvoker<TState>.Invoke
                );
            }
            return this;
        }

        private static class CallbackInvoker<TCallbackState>
        {
            public static void Invoke(Delegate callback, object state)
            {
                ((TweenCallback<TCallbackState>)callback)((TCallbackState)state);
            }
        }

        public bool Equals(TweenHandle other)
        {
            return PoolId == other.PoolId
                && SlotId == other.SlotId
                && Generation == other.Generation;
        }

        public override bool Equals(object obj)
        {
            return obj is TweenHandle other && Equals(other);
        }

        public override int GetHashCode()
        {
            return (PoolId * 397) ^ (SlotId * 31) ^ Generation;
        }

        public static bool operator ==(TweenHandle left, TweenHandle right) => left.Equals(right);

        public static bool operator !=(TweenHandle left, TweenHandle right) => !left.Equals(right);
    }
}
