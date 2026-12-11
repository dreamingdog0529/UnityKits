using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityKits.AssetLoading;
using UnityKits.Pooling;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace UnityKits.AssetLoading.Pooling
{
    public static class AssetPool
    {
        public static AssetPoolBuilder<T> Create<T>(IAssetLoader assetLoader, string address)
            where T : Component
        {
            if (assetLoader is null)
            {
                throw new ArgumentNullException(nameof(assetLoader));
            }

            if (address is null)
            {
                throw new ArgumentNullException(nameof(address));
            }

            if (string.IsNullOrWhiteSpace(address))
            {
                throw new ArgumentException("The address must not be empty or whitespace.", nameof(address));
            }

            return new AssetPoolBuilder<T>(assetLoader, address);
        }
    }

    public sealed class AssetPoolBuilder<T>
        where T : Component
    {
        private readonly IAssetLoader _assetLoader;
        private readonly string _address;
        private Transform? _activeParent;
        private Transform? _inactiveParent;
        private string? _inactiveRootName;
        private bool _hasPrefabPolicyOptions;
        private Func<T, IPooledObjectPolicy<T>>? _policyFactory;
        private int _maxCapacity = ObjectPool<T>.DefaultMaxCapacity;
        private int _maxActive = ObjectPool<T>.UnboundedMaxActive;
        private int _prewarmCount;
        private ILogger? _logger;

        internal AssetPoolBuilder(IAssetLoader assetLoader, string address)
        {
            _assetLoader = assetLoader;
            _address = address;
        }

        public AssetPoolBuilder<T> WithActiveParent(Transform? activeParent)
        {
            _activeParent = activeParent;
            _hasPrefabPolicyOptions = true;
            return this;
        }

        public AssetPoolBuilder<T> WithInactiveParent(Transform? inactiveParent)
        {
            _inactiveParent = inactiveParent;
            _hasPrefabPolicyOptions = true;
            return this;
        }

        public AssetPoolBuilder<T> WithInactiveRootName(string inactiveRootName)
        {
            if (inactiveRootName is null)
            {
                throw new ArgumentNullException(nameof(inactiveRootName));
            }

            if (string.IsNullOrWhiteSpace(inactiveRootName))
            {
                throw new ArgumentException(
                    "Inactive root name must not be empty or whitespace.",
                    nameof(inactiveRootName)
                );
            }

            _inactiveRootName = inactiveRootName;
            _hasPrefabPolicyOptions = true;
            return this;
        }

        public AssetPoolBuilder<T> WithPolicyFactory(Func<T, IPooledObjectPolicy<T>> policyFactory)
        {
            _policyFactory = policyFactory ?? throw new ArgumentNullException(nameof(policyFactory));
            return this;
        }

        public AssetPoolBuilder<T> WithMaxCapacity(int maxCapacity)
        {
            if (maxCapacity < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxCapacity),
                    maxCapacity,
                    "Max capacity must be non-negative."
                );
            }

            _maxCapacity = maxCapacity;
            return this;
        }

        public AssetPoolBuilder<T> WithMaxActive(int maxActive)
        {
            if (maxActive < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxActive),
                    maxActive,
                    "Max active count must be at least 1."
                );
            }

            _maxActive = maxActive;
            return this;
        }

        public AssetPoolBuilder<T> WithPrewarm(int count)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count, "Prewarm count must be non-negative.");
            }

            _prewarmCount = count;
            return this;
        }

        public AssetPoolBuilder<T> WithLogger(ILogger? logger)
        {
            _logger = logger;
            return this;
        }

        public ValueTask<AssetPool<T>> BuildAsync(CancellationToken cancellationToken = default)
        {
            if (_policyFactory is not null && _hasPrefabPolicyOptions)
            {
                throw new InvalidOperationException(
                    "Cannot combine WithPolicyFactory with prefab policy options (WithActiveParent, WithInactiveParent, WithInactiveRootName)."
                );
            }

            var activeParent = _activeParent;
            var inactiveParent = _inactiveParent;
            var inactiveRootName = _inactiveRootName;
            var policyFactory = _policyFactory
                ?? (prefab => new PrefabPoolPolicy<T>(prefab, activeParent, inactiveParent, inactiveRootName));

            return AssetPool<T>.CreateAsyncCore(
                _assetLoader,
                _address,
                policyFactory,
                _maxCapacity,
                _maxActive,
                _prewarmCount,
                _logger,
                cancellationToken
            );
        }
    }

    public sealed class AssetPool<T> : IDisposable
        where T : Component
    {
        private const int FlagFalse = 0;
        private const int FlagTrue = 1;

        private readonly AssetLease<GameObject> _lease;
        private readonly ObjectPool<T> _pool;
        private readonly ILogger? _logger;
        private Action<PoolStats>? _statsChanged;
        private int _disposed;
        private int _leaseReleased;

        private AssetPool(AssetLease<GameObject> lease, ObjectPool<T> pool, ILogger? logger)
        {
            _lease = lease;
            _pool = pool;
            _logger = logger;
            _pool.StatsChanged += OnPoolStatsChanged;
        }

        public ObjectPool<T> Pool => _pool;

        public int CountInactive => _pool.CountInactive;

        public int CountActive => _pool.CountActive;

        public int CountAll => _pool.CountAll;

        public int MaxCapacity => _pool.MaxCapacity;

        public int MaxActive => _pool.MaxActive;

        public int PeakActive => _pool.PeakActive;

        public long TotalRented => _pool.TotalRented;

        public long TotalCreated => _pool.TotalCreated;

        public long TotalDestroyed => _pool.TotalDestroyed;

        public bool IsDisposed => Volatile.Read(ref _disposed) != FlagFalse || _pool.IsDisposed;

        public event Action<PoolStats>? StatsChanged
        {
            add => _statsChanged += value;
            remove => _statsChanged -= value;
        }

        public event Action<T>? Rented
        {
            add => _pool.Rented += value;
            remove => _pool.Rented -= value;
        }

        public event Action<T>? Returned
        {
            add => _pool.Returned += value;
            remove => _pool.Returned -= value;
        }

        public PoolStats GetStats()
        {
            return _pool.GetStats();
        }

        public static ValueTask<AssetPool<T>> CreateAsync(
            IAssetLoader assetLoader,
            string address,
            Transform? activeParent = null,
            Transform? inactiveParent = null,
            int maxCapacity = ObjectPool<T>.DefaultMaxCapacity,
            int prewarmCount = 0,
            ILogger? logger = null,
            CancellationToken cancellationToken = default
        )
        {
            return AssetPool
                .Create<T>(assetLoader, address)
                .WithActiveParent(activeParent)
                .WithInactiveParent(inactiveParent)
                .WithMaxCapacity(maxCapacity)
                .WithPrewarm(prewarmCount)
                .WithLogger(logger)
                .BuildAsync(cancellationToken);
        }

        public static ValueTask<AssetPool<T>> CreateAsync(
            IAssetLoader assetLoader,
            string address,
            Func<T, IPooledObjectPolicy<T>> policyFactory,
            int maxCapacity = ObjectPool<T>.DefaultMaxCapacity,
            int prewarmCount = 0,
            ILogger? logger = null,
            CancellationToken cancellationToken = default
        )
        {
            return AssetPool
                .Create<T>(assetLoader, address)
                .WithPolicyFactory(policyFactory)
                .WithMaxCapacity(maxCapacity)
                .WithPrewarm(prewarmCount)
                .WithLogger(logger)
                .BuildAsync(cancellationToken);
        }

        public PooledHandle<T> Rent()
        {
            return _pool.Rent();
        }

        public bool TryRent(out PooledHandle<T> handle)
        {
            return _pool.TryRent(out handle);
        }

        public void Rent(Action<T> action)
        {
            _pool.Rent(action);
        }

        public TResult Rent<TResult>(Func<T, TResult> func)
        {
            return _pool.Rent(func);
        }

        public void Prewarm(int count)
        {
            _pool.Prewarm(count);
        }

        public void Clear()
        {
            _pool.Clear();
        }

        public void TrimExcess(int maxInactive)
        {
            _pool.TrimExcess(maxInactive);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, FlagTrue) != FlagFalse)
            {
                return;
            }

            var activeCount = _pool.CountActive;
            if (activeCount > 0)
            {
                _logger?.LogWarning(
                    "AssetPool<{TypeName}> was disposed with {CountActive} instance(s) still rented out. They are destroyed when returned.",
                    typeof(T).Name,
                    activeCount
                );
            }

            try
            {
                _pool.Dispose();
            }
            finally
            {
                if (_pool.CountActive == 0)
                {
                    ReleaseLeaseOnce();
                }
            }
        }

        private void OnPoolStatsChanged(PoolStats stats)
        {
            try
            {
                _statsChanged?.Invoke(stats);
            }
            finally
            {
                if (Volatile.Read(ref _disposed) != FlagFalse && stats.CountActive == 0)
                {
                    ReleaseLeaseOnce();
                }
            }
        }

        private void ReleaseLeaseOnce()
        {
            if (Interlocked.Exchange(ref _leaseReleased, FlagTrue) != FlagFalse)
            {
                return;
            }

            _pool.StatsChanged -= OnPoolStatsChanged;
            _lease.Dispose();
        }

        internal static async ValueTask<AssetPool<T>> CreateAsyncCore(
            IAssetLoader assetLoader,
            string address,
            Func<T, IPooledObjectPolicy<T>> policyFactory,
            int maxCapacity,
            int maxActive,
            int prewarmCount,
            ILogger? logger,
            CancellationToken cancellationToken
        )
        {
            var lease = await assetLoader.LoadAsync<GameObject>(address, cancellationToken);

            IPooledObjectPolicy<T>? policy = null;
            ObjectPool<T>? pool = null;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (lease.Asset == null)
                {
                    throw new InvalidOperationException(
                        $"The loaded asset at '{address}' is null or has been destroyed."
                    );
                }

                if (!lease.Asset.TryGetComponent<T>(out var prefab))
                {
                    throw new InvalidOperationException(
                        $"The asset at '{address}' does not have a {typeof(T).Name} component."
                    );
                }

                policy = policyFactory(prefab);
                if (policy is null)
                {
                    throw new InvalidOperationException("The policy factory returned null.");
                }

                pool = new ObjectPool<T>(policy, maxCapacity, maxActive);
                if (prewarmCount > 0)
                {
                    pool.Prewarm(prewarmCount);
                }

                return new AssetPool<T>(lease, pool, logger);
            }
            catch
            {
                if (pool is not null)
                {
                    try
                    {
                        pool.Dispose();
                    }
                    catch (Exception cleanupException)
                    {
                        logger?.LogError(
                            cleanupException,
                            "Failed to dispose pool while cleaning up failed creation of AssetPool<{TypeName}> for '{Address}'.",
                            typeof(T).Name,
                            address
                        );
                    }
                }
                else if (policy is IDisposable disposablePolicy)
                {
                    try
                    {
                        disposablePolicy.Dispose();
                    }
                    catch (Exception cleanupException)
                    {
                        logger?.LogError(
                            cleanupException,
                            "Failed to dispose policy while cleaning up failed creation of AssetPool<{TypeName}> for '{Address}'.",
                            typeof(T).Name,
                            address
                        );
                    }
                }

                try
                {
                    lease.Dispose();
                }
                catch (Exception cleanupException)
                {
                    logger?.LogError(
                        cleanupException,
                        "Failed to release asset lease while cleaning up failed creation of AssetPool<{TypeName}> for '{Address}'.",
                        typeof(T).Name,
                        address
                    );
                }

                throw;
            }
        }
    }
}
