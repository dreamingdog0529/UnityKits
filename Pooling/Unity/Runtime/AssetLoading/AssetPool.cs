using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnityEngine;
using ILogger = Microsoft.Extensions.Logging.ILogger;
using UnityKits.AssetLoading;
using UnityKits.Pooling.Unity;

namespace UnityKits.Pooling.AssetLoading
{
    public sealed class AssetPool<T> : IDisposable
        where T : Component
    {
        private readonly AssetLease<GameObject> _lease;
        private readonly ObjectPool<T> _pool;
        private readonly ILogger? _logger;
        private bool _disposed;

        private AssetPool(AssetLease<GameObject> lease, ObjectPool<T> pool, ILogger? logger)
        {
            _lease = lease;
            _pool = pool;
            _logger = logger;
        }

        public int CountInactive => _pool.CountInactive;

        public int CountActive => _pool.CountActive;

        public int MaxCapacity => _pool.MaxCapacity;

        public static UniTask<AssetPool<T>> CreateAsync(AssetLoader assetLoader, string address, Transform? activeParent = null, Transform? inactiveParent = null, int maxCapacity = ObjectPool<T>.DefaultMaxCapacity, int prewarmCount = 0, ILogger? logger = null, CancellationToken cancellationToken = default)
        {
            return CreateAsync(assetLoader, address, prefab => new PrefabPoolPolicy<T>(prefab, activeParent, inactiveParent), maxCapacity, prewarmCount, logger, cancellationToken);
        }

        public static UniTask<AssetPool<T>> CreateAsync(AssetLoader assetLoader, string address, Func<T, IPooledObjectPolicy<T>> policyFactory, int maxCapacity = ObjectPool<T>.DefaultMaxCapacity, int prewarmCount = 0, ILogger? logger = null, CancellationToken cancellationToken = default)
        {
            if (assetLoader == null)
                throw new ArgumentNullException(nameof(assetLoader));
            if (address == null)
                throw new ArgumentNullException(nameof(address));
            if (string.IsNullOrWhiteSpace(address))
                throw new ArgumentException("The address must not be empty or whitespace.", nameof(address));
            if (policyFactory == null)
                throw new ArgumentNullException(nameof(policyFactory));
            if (maxCapacity < 0)
                throw new ArgumentOutOfRangeException(nameof(maxCapacity));
            if (prewarmCount < 0)
                throw new ArgumentOutOfRangeException(nameof(prewarmCount));

            return CreateAsyncCore(assetLoader, address, policyFactory, maxCapacity, prewarmCount, logger, cancellationToken);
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
                _logger?.LogWarning("AssetPool<{TypeName}> was disposed with {CountActive} instance(s) still rented out. They are destroyed when returned.", typeof(T).Name, _pool.CountActive);

            try
            {
                _pool.Dispose();
            }
            finally
            {
                _lease.Dispose();
            }
        }

        private static async UniTask<AssetPool<T>> CreateAsyncCore(AssetLoader assetLoader, string address, Func<T, IPooledObjectPolicy<T>> policyFactory, int maxCapacity, int prewarmCount, ILogger? logger, CancellationToken cancellationToken)
        {
            var lease = await assetLoader.LoadAsync<GameObject>(address, cancellationToken);

            IPooledObjectPolicy<T>? policy = null;
            ObjectPool<T>? pool = null;
            try
            {
                if (!lease.Asset.TryGetComponent<T>(out var prefab))
                    throw new InvalidOperationException($"The asset at '{address}' does not have a {typeof(T).Name} component.");

                policy = policyFactory(prefab);
                if (policy == null)
                    throw new InvalidOperationException("The policy factory returned null.");

                pool = new ObjectPool<T>(policy, maxCapacity);
                if (prewarmCount > 0)
                    pool.Prewarm(prewarmCount);

                return new AssetPool<T>(lease, pool, logger);
            }
            catch
            {
                if (pool != null)
                    pool.Dispose();
                else if (policy is IDisposable disposablePolicy)
                    disposablePolicy.Dispose();

                lease.Dispose();
                throw;
            }
        }
    }
}
