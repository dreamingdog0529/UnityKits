using System;
using System.Text.Json;
using UnityKits.Debug;

namespace UnityKits.Pathfinding.Debug
{
    public static class PathfindingDebugExtensions
    {
        public static IDisposable BindDebug(
            this IPathfindingWorld world,
            DebugHub hub,
            string sectionName = "pathfinding"
        )
        {
            if (world is null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            if (hub is null)
            {
                throw new ArgumentNullException(nameof(hub));
            }

            if (string.IsNullOrWhiteSpace(sectionName))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            }

            return hub.Register(new PathfindingDebugSection(world, sectionName));
        }

        private sealed class PathfindingDebugSection : IDebugSection
        {
            private readonly IPathfindingWorld _world;

            public PathfindingDebugSection(IPathfindingWorld world, string name)
            {
                _world = world;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() =>
                JsonSerializer.SerializeToElement(
                    new
                    {
                        worldVersion = _world.WorldVersion,
                        pendingRequestCount = _world.PendingRequestCount,
                        activeChunkCount = _world.ActiveChunkCount,
                        allocatedDynamicChunkCount = _world.AllocatedDynamicChunkCount,
                        dirtyChunkCount = _world.DirtyChunkCount,
                        avoidanceAgentCount = _world.Avoidance.ActiveAgentCount,
                    }
                );
        }
    }
}
