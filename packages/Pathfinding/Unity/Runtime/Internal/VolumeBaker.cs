using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Pathfinding.AStar;

namespace UnityKits.Pathfinding.Internal
{
    internal static class VolumeBaker
    {
        public static VoxelVolumeData BakeFromPhysicsScene(
            Bounds worldBounds,
            float voxelSize,
            int layerMask = ~0,
            QueryTriggerInteraction triggerInteraction = QueryTriggerInteraction.Ignore,
            IReadOnlyList<AreaVolumeDescriptor>? staticAreaVolumes = null
        )
        {
            var safeVoxelSize = math.max(0.05f, voxelSize);
            var invVoxelSize = 1f / safeVoxelSize;
            var origin = (float3)worldBounds.min;
            var minVoxel = int3.zero;
            var maxVoxel = (int3)math.ceil((float3)worldBounds.size * invVoxelSize);
            var minChunk = VoxelMathUnity.VoxelToChunk(minVoxel);
            var maxChunk = VoxelMathUnity.VoxelToChunk(math.max(minVoxel, maxVoxel - new int3(1)));

            var volume = new VoxelVolumeData(safeVoxelSize, origin, minChunk, maxChunk, (float3)worldBounds.size);
            var halfExtents = new Vector3(safeVoxelSize * 0.48f, safeVoxelSize * 0.48f, safeVoxelSize * 0.48f);
            var overlapBuffer = new Collider[1];

            for (var z = 0; z < maxVoxel.z; z++)
            {
                for (var y = 0; y < maxVoxel.y; y++)
                {
                    for (var x = 0; x < maxVoxel.x; x++)
                    {
                        var v = new int3(x, y, z);
                        var center = VoxelMathUnity.VoxelCenterToWorld(v, origin, safeVoxelSize);
                        var hits = Physics.OverlapBoxNonAlloc(
                            center,
                            halfExtents,
                            overlapBuffer,
                            Quaternion.identity,
                            layerMask,
                            triggerInteraction
                        );
                        if (hits > 0)
                        {
                            volume.SetStaticVoxel(v, VoxelOccupancy.SolidStatic);
                        }
                    }
                }
            }

            // Collect static PathfindingAreaVolumes from scene when not explicitly supplied
            List<AreaVolumeDescriptor>? sortedAreas = null;
            if (staticAreaVolumes != null && staticAreaVolumes.Count > 0)
            {
                sortedAreas = new List<AreaVolumeDescriptor>(staticAreaVolumes);
            }
            else
            {
                var sceneVolumes = Object.FindObjectsByType<PathfindingAreaVolume>(FindObjectsInactive.Exclude);
                if (sceneVolumes != null && sceneVolumes.Length > 0)
                {
                    sortedAreas = new List<AreaVolumeDescriptor>(sceneVolumes.Length);
                    for (var i = 0; i < sceneVolumes.Length; i++)
                    {
                        var comp = sceneVolumes[i];
                        if (comp != null && comp.isActiveAndEnabled && comp.Mode == AreaVolumeMode.StaticBake)
                        {
                            sortedAreas.Add(comp.BuildDescriptor());
                        }
                    }
                }
            }

            if (sortedAreas != null && sortedAreas.Count > 0)
            {
                sortedAreas.Sort((a, b) => a.Priority.CompareTo(b.Priority));
                for (var i = 0; i < sortedAreas.Count; i++)
                {
                    var areaDesc = sortedAreas[i];
                    var aBounds = areaDesc.ComputeWorldBounds().ToBounds();
                    var minV = math.max(minVoxel, VoxelMathUnity.WorldToVoxel(aBounds.min, origin, invVoxelSize));
                    var maxV = math.min(
                        maxVoxel - new int3(1),
                        VoxelMathUnity.WorldToVoxel(aBounds.max, origin, invVoxelSize)
                    );

                    for (var z = minV.z; z <= maxV.z; z++)
                    {
                        for (var y = minV.y; y <= maxV.y; y++)
                        {
                            for (var x = minV.x; x <= maxV.x; x++)
                            {
                                var v = new int3(x, y, z);
                                var center = VoxelMathUnity.VoxelCenterToWorld(v, origin, safeVoxelSize);
                                if (!areaDesc.ContainsPoint(center.ToNavVec3()))
                                {
                                    continue;
                                }

                                var existing = volume.GetStaticCell(v);
                                if (existing.IsEmpty)
                                {
                                    volume.SetStaticVoxel(
                                        v,
                                        VoxelOccupancy.Empty,
                                        areaDesc.AreaId,
                                        existing.QuantizedNormal,
                                        existing.Flags
                                    );
                                }
                            }
                        }
                    }
                }
            }

            volume.RebuildAllDerivedFields();
            return volume;
        }
    }
}
