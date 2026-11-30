using System.Collections.Generic;

namespace EaseChain.Internal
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
        bool IsAlive(int slotId, int generation);
        bool HasPendingFinish(int slotId, int generation);
        float GetProgress(int slotId, int generation);
        TweenFinish GetFinish(int slotId, int generation);
        void Cancel(int slotId, int generation);
        void Complete(int slotId, int generation);
        void Abandon(int slotId, int generation);
        void AddCompleteCallback(
            int slotId,
            int generation,
            System.Delegate callback,
            object state,
            System.Action<System.Delegate, object> invoker
        );
        void AddCancelCallback(
            int slotId,
            int generation,
            System.Delegate callback,
            object state,
            System.Action<System.Delegate, object> invoker
        );
    }

    internal static class PoolRegistry
    {
        private static readonly List<IPool> Pools = new List<IPool>();
        private static readonly List<IPoolOps> Ops = new List<IPoolOps>();

        public static int Register(IPool pool)
        {
            pool.PoolId = Pools.Count;
            Pools.Add(pool);
            Ops.Add((IPoolOps)pool);
            return pool.PoolId;
        }

        public static IPoolOps GetOps(int poolId)
        {
            return poolId >= 0 && poolId < Ops.Count ? Ops[poolId] : null;
        }

        public static List<IPool> All => Pools;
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
