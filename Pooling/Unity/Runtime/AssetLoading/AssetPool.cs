using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityKits.AssetLoading;
using UnityKits.Pooling.Unity;

namespace UnityKits.Pooling.AssetLoading
{
    public sealed class AssetPool<T> : IDisposable
        where T : Component
    {
        private readonly AssetLease<GameObject> _lease;
        private readonly ObjectPool<T> _pool;
        private bool _disposed;

        private AssetPool(AssetLease<GameObject> lease, ObjectPool<T> pool)
        {
            _lease = lease;
            _pool = pool;
        }

        public int CountInactive => _pool.CountInactive;

        public int CountActive => _pool.CountActive;

        public int MaxCapacity => _pool.MaxCapacity;

        public static UniTask<AssetPool<T>> CreateAsync(AssetLoader assetLoader, string address, Transform? activeParent = null, Transform? inactiveParent = null, int maxCapacity = ObjectPool<T>.DefaultMaxCapacity, int prewarmCount = 0, CancellationToken cancellationToken = default)
        {
            return CreateAsync(assetLoader, address, prefab => new PrefabPoolPolicy<T>(prefab, activeParent, inactiveParent), maxCapacity, prewarmCount, cancellationToken);
        }

        public static UniTask<AssetPool<T>> CreateAsync(AssetLoader assetLoader, string address, Func<T, IPooledObjectPolicy<T>> policyFactory, int maxCapacity = ObjectPool<T>.DefaultMaxCapacity, int prewarmCount = 0, CancellationToken cancellationToken = default)
        {
            if (assetLoader == null)
                throw new ArgumentNullException(nameof(assetLoader));
            if (address == null)
                throw new ArgumentNullException(nameof(address));
            if (policyFactory == null)
                throw new ArgumentNullException(nameof(policyFactory));
            if (prewarmCount < 0)
                throw new ArgumentOutOfRangeException(nameof(prewarmCount));

            return CreateAsyncCore(assetLoader, address, policyFactory, maxCapacity, prewarmCount, cancellationToken);
        }

        public PooledHandle<T> Rent()
        {
            return _pool.Rent();
        }

        public void Prewarm(int count)
        {
            _pool.Prewarm(count);
        }

        public void Clear()
        {
            _pool.Clear();
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;

            if (_pool.CountActive > 0)
                Debug.LogWarning($"AssetPool<{typeof(T).Name}> was disposed with {_pool.CountActive} instance(s) still rented out. They are destroyed when returned.");

            _pool.Dispose();
            _lease.Dispose();
        }

        private static async UniTask<AssetPool<T>> CreateAsyncCore(AssetLoader assetLoader, string address, Func<T, IPooledObjectPolicy<T>> policyFactory, int maxCapacity, int prewarmCount, CancellationToken cancellationToken)
        {
            var lease = await assetLoader.LoadAsync<GameObject>(address, cancellationToken);

            ObjectPool<T>? pool = null;
            try
            {
                if (!lease.Asset.TryGetComponent<T>(out var prefab))
                    throw new InvalidOperationException($"The asset at '{address}' does not have a {typeof(T).Name} component.");

                var policy = policyFactory(prefab);
                if (policy == null)
                    throw new InvalidOperationException("The policy factory returned null.");

                pool = new ObjectPool<T>(policy, maxCapacity);
                if (prewarmCount > 0)
                    pool.Prewarm(prewarmCount);

                return new AssetPool<T>(lease, pool);
            }
            catch
            {
                if (pool != null)
                    pool.Dispose();

                lease.Dispose();
                throw;
            }
        }
    }
}
