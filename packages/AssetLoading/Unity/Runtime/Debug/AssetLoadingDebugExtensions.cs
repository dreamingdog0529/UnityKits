using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text.Json;
using UnityKits.Debug.Signals;

namespace UnityKits.AssetLoading.Debug
{
    public static class AssetLoadingDebugExtensions
    {
        private const string DefaultLoaderName = "default";
        private const string DefaultSectionName = "assetLoading";
        private const string NullAssetTypeName = "null";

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
            var effectiveName = trimmedName ?? DefaultLoaderName;
            string effectiveSection;
            if (sectionName is not null)
            {
                effectiveSection = sectionName.Trim();
                if (effectiveSection.Length == 0)
                {
                    throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
                }
            }
            else
            {
                effectiveSection = trimmedName is null ? DefaultSectionName : $"{DefaultSectionName}.{trimmedName}";
            }

            return host.RegisterSection(new AssetLoaderDebugSection(loader, effectiveName, effectiveSection));
        }

        private sealed class AssetLoaderDebugSection : ISignalSection
        {
            private readonly IAssetLoader _loader;
            private readonly string _loaderName;
            private readonly List<AssetEntrySnapshot> _entryBuffer = new();
            private readonly ArrayBufferWriter<byte> _jsonBuffer = new();

            public AssetLoaderDebugSection(IAssetLoader loader, string loaderName, string sectionName)
            {
                _loader = loader;
                _loaderName = loaderName;
                Name = sectionName;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                lock (_entryBuffer)
                {
                    try
                    {
                        var snapshot = _loader.CaptureSnapshot(_entryBuffer);
                        var stats = snapshot.Stats;

                        _jsonBuffer.Clear();
                        using (var writer = new Utf8JsonWriter(_jsonBuffer))
                        {
                            writer.WriteStartObject();
                            writer.WriteString("loaderName", _loaderName);
                            writer.WriteBoolean("isDisposed", snapshot.IsDisposed);
                            writer.WriteNumber("loadedCount", stats.LoadedCount);
                            writer.WriteNumber("pendingCount", stats.PendingCount);
                            writer.WriteNumber("totalLeaseCount", stats.TotalLeaseCount);
                            writer.WriteNumber("totalLoads", stats.TotalLoads);
                            writer.WriteNumber("cacheHits", stats.CacheHits);
                            writer.WriteNumber("dedupHits", stats.DedupHits);
                            writer.WriteNumber("totalReleases", stats.TotalReleases);
                            writer.WriteNumber("totalFailures", stats.TotalFailures);
                            writer.WriteNumber("totalCancellations", stats.TotalCancellations);
                            writer.WriteStartArray("entries");
                            for (var i = 0; i < _entryBuffer.Count; i++)
                            {
                                var entry = _entryBuffer[i];
                                writer.WriteStartObject();
                                writer.WriteString("address", entry.Key.Address);
                                writer.WriteString("assetType", entry.Key.AssetType?.Name ?? NullAssetTypeName);
                                writer.WriteNumber("leaseCount", entry.LeaseCount);
                                writer.WriteEndObject();
                            }

                            writer.WriteEndArray();
                            writer.WriteEndObject();
                        }

                        using var document = JsonDocument.Parse(_jsonBuffer.WrittenMemory);
                        return document.RootElement.Clone();
                    }
                    finally
                    {
                        _entryBuffer.Clear();
                    }
                }
            }
        }
    }
}
