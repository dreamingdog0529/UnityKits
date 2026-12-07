using System;
using System.Text.Json;
using UnityKits.Debug;

namespace UnityKits.AssetLoading.Debug
{
    public static class AssetLoadingDebugExtensions
    {
        public static IDisposable BindDebug(
            this IAssetLoader loader,
            DebugHub hub,
            string? loaderName = null,
            string? sectionName = null
        )
        {
            if (loader is null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            if (hub is null)
            {
                throw new ArgumentNullException(nameof(hub));
            }

            var effectiveName = string.IsNullOrWhiteSpace(loaderName) ? "default" : loaderName!;
            var effectiveSection = sectionName
                ?? (string.IsNullOrWhiteSpace(loaderName) ? "assetLoading" : $"assetLoading.{loaderName}");
            if (string.IsNullOrWhiteSpace(effectiveSection))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            }

            return hub.Register(new AssetLoaderDebugSection(loader, effectiveName, effectiveSection));
        }

        private sealed class AssetLoaderDebugSection : IDebugSection
        {
            private readonly IAssetLoader _loader;
            private readonly string _loaderName;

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
                var loadedEntries = _loader.GetLoadedEntries();
                var entries = new object[loadedEntries.Count];
                for (var i = 0; i < loadedEntries.Count; i++)
                {
                    var entry = loadedEntries[i];
                    entries[i] = new
                    {
                        address = entry.Key.Address,
                        assetType = entry.Key.AssetType.Name,
                        leaseCount = entry.LeaseCount,
                    };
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
