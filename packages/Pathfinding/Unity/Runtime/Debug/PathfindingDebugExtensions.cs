using System;
using System.Buffers;
using System.Text.Json;
using UnityKits.Debug.Signals;

namespace UnityKits.Pathfinding.Debug
{
    public static class PathfindingDebugExtensions
    {
        public static IDisposable BindDebug(
            this IPathfindingWorld world,
            SignalHost host,
            string sectionName = "pathfinding"
        )
        {
            if (world is null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            if (string.IsNullOrWhiteSpace(sectionName))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            }

            return host.RegisterSection(new PathfindingDebugSection(world, sectionName));
        }

        private static JsonElement WriteDisposedJson()
        {
            var buffer = new ArrayBufferWriter<byte>(64);
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteBoolean("disposed", true);
                writer.WriteEndObject();
            }

            using var doc = JsonDocument.Parse(buffer.WrittenMemory);
            return doc.RootElement.Clone();
        }

        private static JsonElement WriteErrorJson(string errorMessage)
        {
            var buffer = new ArrayBufferWriter<byte>(128);
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteBoolean("disposed", false);
                writer.WriteString("error", errorMessage);
                writer.WriteEndObject();
            }

            using var doc = JsonDocument.Parse(buffer.WrittenMemory);
            return doc.RootElement.Clone();
        }

        private static JsonElement WriteSnapshotJson(
            uint worldVersion,
            int pendingRequestCount,
            int activeChunkCount,
            int allocatedDynamicChunkCount,
            int dirtyChunkCount,
            int avoidanceAgentCount
        )
        {
            var buffer = new ArrayBufferWriter<byte>(256);
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteNumber("worldVersion", worldVersion);
                writer.WriteNumber("pendingRequestCount", pendingRequestCount);
                writer.WriteNumber("activeChunkCount", activeChunkCount);
                writer.WriteNumber("allocatedDynamicChunkCount", allocatedDynamicChunkCount);
                writer.WriteNumber("dirtyChunkCount", dirtyChunkCount);
                writer.WriteNumber("avoidanceAgentCount", avoidanceAgentCount);
                writer.WriteEndObject();
            }

            using var doc = JsonDocument.Parse(buffer.WrittenMemory);
            return doc.RootElement.Clone();
        }

        private sealed class PathfindingDebugSection : ISignalSection
        {
            private readonly IPathfindingWorld _world;

            public PathfindingDebugSection(IPathfindingWorld world, string name)
            {
                _world = world;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                try
                {
                    var worldVersion = _world.WorldVersion;
                    var pendingRequestCount = _world.PendingRequestCount;
                    var activeChunkCount = _world.ActiveChunkCount;
                    var allocatedDynamicChunkCount = _world.AllocatedDynamicChunkCount;
                    var dirtyChunkCount = _world.DirtyChunkCount;
                    var avoidance = _world.Avoidance;
                    var avoidanceAgentCount = avoidance is not null ? avoidance.ActiveAgentCount : 0;

                    return WriteSnapshotJson(
                        worldVersion,
                        pendingRequestCount,
                        activeChunkCount,
                        allocatedDynamicChunkCount,
                        dirtyChunkCount,
                        avoidanceAgentCount
                    );
                }
                catch (ObjectDisposedException)
                {
                    return WriteDisposedJson();
                }
                catch (Exception ex)
                {
                    return WriteErrorJson(ex.Message);
                }
            }
        }
    }
}
