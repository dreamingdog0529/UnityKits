using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace UnityKits.Pathfinding.Crowd.Entities
{
    public struct CrowdAgentEntityData : IComponentData
    {
        public int WorldId;
        public LocomotionMode Mode;
        public int LocalAgentIndex;
        public uint AgentGeneration;
        public byte AlignToSurfaceNormal;
    }

    public struct CrowdAgentEntityVelocity : IComponentData
    {
        public float3 Value;
    }

    public struct CrowdAgentEntityNormal : IComponentData
    {
        public float3 Value;
    }

    // Lightweight registry binding CrowdNavigationWorld instances to integer WorldIds for Entities sync systems.
    public static class CrowdEntityWorldRegistry
    {
        private static readonly object SyncLock = new();
        private static readonly Dictionary<int, CrowdNavigationWorld> Worlds = new();
        private static int _nextWorldId = 1;

        public static int Register(CrowdNavigationWorld world)
        {
            if (world == null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            lock (SyncLock)
            {
                var id = _nextWorldId++;
                if (id <= 0)
                {
                    id = _nextWorldId = 1;
                    _nextWorldId++;
                }

                Worlds[id] = world;
                return id;
            }
        }

        public static bool Unregister(int worldId)
        {
            lock (SyncLock)
            {
                return Worlds.Remove(worldId);
            }
        }

        public static bool TryBindEntityAgent(
            CrowdNavigationWorld world,
            int worldId,
            CrowdAgentHandle handle,
            out CrowdAgentEntityData data
        )
        {
            if (world != null && world.TryGetLocalAgentInfo(handle, out var mode, out var localIndex))
            {
                data = new CrowdAgentEntityData
                {
                    WorldId = worldId,
                    Mode = mode,
                    LocalAgentIndex = localIndex,
                    AgentGeneration = handle._generation,
                    AlignToSurfaceNormal = (byte)(mode == LocomotionMode.Surface ? 1 : 0),
                };
                return true;
            }

            data = default;
            return false;
        }

        internal static void CopyRegisteredWorlds(List<(int WorldId, CrowdNavigationWorld World)> destination)
        {
            destination.Clear();
            lock (SyncLock)
            {
                foreach (var kvp in Worlds)
                {
                    destination.Add((kvp.Key, kvp.Value));
                }
            }
        }
    }
}
