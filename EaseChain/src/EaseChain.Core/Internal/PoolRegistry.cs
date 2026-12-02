using System.Collections.Generic;

namespace UnityKits.EaseChain.Internal
{
    internal interface IPool
    {
        int PoolId { get; set; }
        int ActiveCount { get; }
        void Update(float deltaTime, bool unscaledChannel);
        void EndPass();
        bool DrainPending();
        void CollectLive(List<TweenHandle> into);
    }

    internal interface IPoolOps
    {
        bool IsAlive(TweenHandle handle);
        bool HasPendingFinish(TweenHandle handle);
        float GetProgress(TweenHandle handle);
        TweenFinish GetFinish(TweenHandle handle);
        void Cancel(TweenHandle handle);
        void Complete(TweenHandle handle);
        void Abandon(TweenHandle handle);
        void AddCompleteCallback(TweenHandle handle, System.Delegate callback, object? state, System.Action<System.Delegate, object?> invoker);
        void AddCancelCallback(TweenHandle handle, System.Delegate callback, object? state, System.Action<System.Delegate, object?> invoker);
    }

    internal static class PoolRegistry
    {
        private static readonly List<IPool> _pools = new List<IPool>();

        public static int Register(IPool pool)
        {
            pool.PoolId = _pools.Count;
            _pools.Add(pool);
            return pool.PoolId;
        }

        public static List<IPool> All => _pools;
    }

    internal static class PoolHolder<TValue, TInterpolator, TState>
        where TInterpolator : struct, ITweenInterpolator<TValue>
    {
        public static readonly TweenPool<TValue, TInterpolator, TState> Instance = Create();

        private static TweenPool<TValue, TInterpolator, TState> Create()
        {
            var pool = new TweenPool<TValue, TInterpolator, TState>();
            PoolRegistry.Register(pool);
            return pool;
        }
    }
}
