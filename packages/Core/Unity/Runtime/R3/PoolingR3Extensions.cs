#pragma warning disable CS1591
using System;
using R3;

namespace UnityKits.Pooling
{
    public static class PoolingR3Extensions
    {
        public static Observable<PoolStats> ObserveStats<T>(this ObjectPool<T> pool, bool replayCurrent = true)
            where T : class
        {
            if (pool is null)
            {
                throw new ArgumentNullException(nameof(pool));
            }

            return new PoolStatsObservable<T>(pool, replayCurrent);
        }

        public static Observable<int> ObserveCountActive<T>(this ObjectPool<T> pool, bool replayCurrent = true)
            where T : class
        {
            if (pool is null)
            {
                throw new ArgumentNullException(nameof(pool));
            }

            return new PoolCountObservable<T>(pool, observeActive: true, replayCurrent);
        }

        public static Observable<int> ObserveCountInactive<T>(this ObjectPool<T> pool, bool replayCurrent = true)
            where T : class
        {
            if (pool is null)
            {
                throw new ArgumentNullException(nameof(pool));
            }

            return new PoolCountObservable<T>(pool, observeActive: false, replayCurrent);
        }

        public static Observable<T> ObserveRented<T>(this ObjectPool<T> pool)
            where T : class
        {
            if (pool is null)
            {
                throw new ArgumentNullException(nameof(pool));
            }

            return new PoolItemEventObservable<T>(pool, observeRented: true);
        }

        public static Observable<T> ObserveReturned<T>(this ObjectPool<T> pool)
            where T : class
        {
            if (pool is null)
            {
                throw new ArgumentNullException(nameof(pool));
            }

            return new PoolItemEventObservable<T>(pool, observeRented: false);
        }
    }
}
