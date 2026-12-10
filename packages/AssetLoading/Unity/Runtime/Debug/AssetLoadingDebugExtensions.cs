using System;
using System.Collections.Generic;
using System.Text.Json;
using UnityKits.Debug.Signals;

namespace UnityKits.AssetLoading.Debug
{
    public static class AssetLoadingDebugExtensions
    {
        public static IDisposable BindDebug(
            this IAssetLoader loader,
            SignalHost host,
            string? loaderName = null,
            string? sectionName = null
        )
        {
            if (loader is null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            var trimmedName = string.IsNullOrWhiteSpace(loaderName) ? null : loaderName!.Trim();
            var effectiveName = trimmedName ?? "default";
            var effectiveSection = sectionName
                ?? (trimmedName is null ? "assetLoading" : $"assetLoading.{trimmedName}");
            if (string.IsNullOrWhiteSpace(effectiveSection))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            }

            return host.RegisterSection(new AssetLoaderDebugSection(loader, effectiveName, effectiveSection));
        }

        private sealed class AssetLoaderDebugSection : ISignalSection
        {
            private readonly IAssetLoader _loader;
            private readonly string _loaderName;
            private readonly List<AssetEntrySnapshot> _entryBuffer = new();

            public AssetLoaderDebugSection(IAssetLoader loader, string loaderName, string sectionName)
            {
                _loader = loader;
                _loaderName = loaderName;
                Name = sectionName;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                var stats = _loader.GetStats();
                object[] entries;
                lock (_entryBuffer)
                {
                    _loader.CopyLoadedEntries(_entryBuffer);
                    entries = _entryBuffer.Count == 0 ? Array.Empty<object>() : new object[_entryBuffer.Count];
                    for (var i = 0; i < _entryBuffer.Count; i++)
                    {
                        var entry = _entryBuffer[i];
                        entries[i] = new
                        {
                            address = entry.Key.Address,
                            assetType = entry.Key.AssetType?.Name ?? "null",
                            leaseCount = entry.LeaseCount,
                        };
                    }
                }

                return JsonSerializer.SerializeToElement(
                    new
                    {
                        loaderName = _loaderName,
                        isDisposed = _loader.IsDisposed,
                        loadedCount = stats.LoadedCount,
                        pendingCount = stats.PendingCount,
                        totalLeaseCount = stats.TotalLeaseCount,
                        totalLoads = stats.TotalLoads,
                        cacheHits = stats.CacheHits,
                        dedupHits = stats.DedupHits,
                        totalReleases = stats.TotalReleases,
                        totalFailures = stats.TotalFailures,
                        totalCancellations = stats.TotalCancellations,
                        entries,
                    }
                );
            }
        }
    }
}
