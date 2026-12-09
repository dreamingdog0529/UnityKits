using System;
using System.IO;
using System.Text.Json;
using UnityKits.Debug.Signals;

namespace UnityKits.Pooling.Debug
{
    public static class PoolingDebugExtensions
    {
        public static IDisposable BindDebug<T>(
            this ObjectPool<T> pool,
            SignalHost host,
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

            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            if (poolName is null)
            {
                throw new ArgumentNullException(nameof(poolName));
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

            return host.Register(
                new PoolDebugSection<T>(pool, poolName, effectiveSection),
                SignalNode.Button(
                    $"{effectivePrefix}.clear",
                    () =>
                    {
                        if (!pool.IsDisposed)
                        {
                            pool.Clear();
                        }
                    },
                    label: $"Clear {poolName}",
                    isEnabled: () => !pool.IsDisposed && pool.CountInactive > 0
                )
            );
        }

        private sealed class PoolDebugSection<T> : ISignalSection
            where T : class
        {
            private readonly ObjectPool<T> _pool;
            private readonly string _poolName;
            private readonly string _itemTypeName;

            public PoolDebugSection(ObjectPool<T> pool, string poolName, string sectionName)
            {
                _pool = pool;
                _poolName = poolName;
                _itemTypeName = typeof(T).Name;
                Name = sectionName;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                var stats = _pool.GetStats();
                using var stream = new MemoryStream();
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    writer.WriteString("poolName", _poolName);
                    writer.WriteString("itemType", _itemTypeName);
                    writer.WriteNumber("countActive", stats.CountActive);
                    writer.WriteNumber("countInactive", stats.CountInactive);
                    writer.WriteNumber("countAll", stats.CountAll);
                    writer.WriteNumber("maxCapacity", stats.MaxCapacity);

                    if (stats.MaxActive == ObjectPool<T>.UnboundedMaxActive)
                    {
                        writer.WriteNull("maxActive");
                    }
                    else
                    {
                        writer.WriteNumber("maxActive", stats.MaxActive);
                    }

                    writer.WriteNumber("peakActive", stats.PeakActive);
                    writer.WriteNumber("totalRented", stats.TotalRented);
                    writer.WriteNumber("totalCreated", stats.TotalCreated);
                    writer.WriteNumber("totalDestroyed", stats.TotalDestroyed);
                    writer.WriteBoolean("isDisposed", _pool.IsDisposed);
                    writer.WriteEndObject();
                }

                stream.Position = 0;
                using var document = JsonDocument.Parse(stream);
                return document.RootElement.Clone();
            }
        }
    }
}
