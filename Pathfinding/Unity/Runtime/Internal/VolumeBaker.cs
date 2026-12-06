using Unity.Mathematics;
using UnityEngine;

namespace UnityKits.Pathfinding.Internal
{
    internal static class VolumeBaker
    {
        public static VoxelVolumeData BakeFromPhysicsScene(Bounds worldBounds, float voxelSize, int layerMask = ~0, QueryTriggerInteraction triggerInteraction = QueryTriggerInteraction.Ignore)
        {
            var safeVoxelSize = math.max(0.05f, voxelSize);
            var invVoxelSize = 1f / safeVoxelSize;
            var origin = (float3)worldBounds.min;
            var minVoxel = int3.zero;
            var maxVoxel = (int3)math.ceil((float3)worldBounds.size * invVoxelSize);
            var minChunk = VoxelGridCoord.VoxelToChunk(minVoxel);
            var maxChunk = VoxelGridCoord.VoxelToChunk(math.max(minVoxel, maxVoxel - new int3(1)));

            var volume = new VoxelVolumeData(safeVoxelSize, origin, minChunk, maxChunk);
            var halfExtents = new Vector3(safeVoxelSize * 0.48f, safeVoxelSize * 0.48f, safeVoxelSize * 0.48f);
            var overlapBuffer = new Collider[1];

            for (var z = 0; z < maxVoxel.z; z++)
            {
                for (var y = 0; y < maxVoxel.y; y++)
                {
                    for (var x = 0; x < maxVoxel.x; x++)
                    {
                        var v = new int3(x, y, z);
                        var center = VoxelGridCoord.VoxelCenterToWorld(v, origin, safeVoxelSize);
                        var hits = Physics.OverlapBoxNonAlloc(center, halfExtents, overlapBuffer, Quaternion.identity, layerMask, triggerInteraction);
                        if (hits > 0)
                        {
                            volume.SetStaticVoxel(v, VoxelOccupancy.SolidStatic);
                        }
                    }
                }
            }

            volume.RebuildAllDerivedFields();
            return volume;
        }
    }
}
