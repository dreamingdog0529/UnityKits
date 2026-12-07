using System;
using System.Text.Json;
using UnityKits.Debug;

namespace UnityKits.Pooling.Debug
{
    public static class PoolingDebugExtensions
    {
        public static IDisposable BindDebug<T>(
            this ObjectPool<T> pool,
            DebugHub hub,
            string poolName,
            string? sectionName = null,
            string? controlPrefix = null
        )
            where T : class
        {
            if (pool is null)
            {
                throw new ArgumentNullException(nameof(pool));
            }

            if (hub is null)
            {
                throw new ArgumentNullException(nameof(hub));
            }

            if (string.IsNullOrWhiteSpace(poolName))
            {
                throw new ArgumentException("Pool name must not be empty or whitespace.", nameof(poolName));
            }

            var effectiveSection = sectionName ?? $"pooling.{poolName}";
            var effectivePrefix = controlPrefix ?? $"pooling.{poolName}";
            if (string.IsNullOrWhiteSpace(effectiveSection))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            }

            if (string.IsNullOrWhiteSpace(effectivePrefix))
            {
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));
            }

            return hub.Register(
                new PoolDebugSection<T>(pool, poolName, effectiveSection),
                new DebugButton(
                    $"{effectivePrefix}.clear",
                    () => pool.Clear(),
                    label: $"Clear {poolName}",
                    isInteractable: () => !pool.IsDisposed && pool.CountInactive > 0
                )
            );
        }

        private sealed class PoolDebugSection<T> : IDebugSection
            where T : class
        {
            private readonly ObjectPool<T> _pool;
            private readonly string _poolName;

            public PoolDebugSection(ObjectPool<T> pool, string poolName, string sectionName)
            {
                _pool = pool;
                _poolName = poolName;
                Name = sectionName;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                var stats = _pool.GetStats();
                return JsonSerializer.SerializeToElement(
                    new
                    {
                        poolName = _poolName,
                        itemType = typeof(T).Name,
                        countActive = stats.CountActive,
                        countInactive = stats.CountInactive,
                        countAll = stats.CountAll,
                        maxCapacity = stats.MaxCapacity,
                        maxActive = stats.MaxActive == ObjectPool<T>.UnboundedMaxActive ? (int?)null : stats.MaxActive,
                        peakActive = stats.PeakActive,
                        totalRented = stats.TotalRented,
                        totalCreated = stats.TotalCreated,
                        totalDestroyed = stats.TotalDestroyed,
                    }
                );
            }
        }
    }
}
