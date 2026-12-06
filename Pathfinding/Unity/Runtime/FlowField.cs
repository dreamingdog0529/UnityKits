using System;
using Unity.Collections;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding
{
    public sealed class FlowField : IDisposable
    {
        private NativeHashMap<long, float> _integrationField;
        private NativeHashMap<long, float3> _flowVectors;
        private readonly float3 _origin;
        private readonly float _voxelSize;
        private readonly float _invVoxelSize;
        private bool _disposed;

        public float3 GoalWorld { get; }
        public LocomotionMode Mode { get; }
        public int CoveredVoxelCount => _integrationField.IsCreated ? _integrationField.Count : 0;

        internal FlowField(in VoxelVolumeReadOnly volume, float3 goalWorld, in AgentProfile profile, int maxRangeVoxels)
        {
            GoalWorld = goalWorld;
            Mode = profile.Mode;
            _origin = volume.Origin;
            _voxelSize = volume.VoxelSize;
            _invVoxelSize = volume.InvVoxelSize;

            var cap = math.clamp(maxRangeVoxels * maxRangeVoxels * 4, 256, 65536);
            _integrationField = new NativeHashMap<long, float>(cap, Allocator.Persistent);
            _flowVectors = new NativeHashMap<long, float3>(cap, Allocator.Persistent);

            Build(in volume, goalWorld, in profile, math.max(1, maxRangeVoxels));
        }

        public bool TrySampleDirection(float3 worldPosition, out float3 direction)
        {
            if (_disposed)
            {
                direction = float3.zero;
                return false;
            }

            var v = VoxelGridCoord.WorldToVoxel(worldPosition, _origin, _invVoxelSize);
            return _flowVectors.TryGetValue(VoxelGridCoord.PackKey(v), out direction);
        }

        public bool TrySampleCost(float3 worldPosition, out float cost)
        {
            if (_disposed)
            {
                cost = float.MaxValue;
                return false;
            }

            var v = VoxelGridCoord.WorldToVoxel(worldPosition, _origin, _invVoxelSize);
            return _integrationField.TryGetValue(VoxelGridCoord.PackKey(v), out cost);
        }

        private void Build(in VoxelVolumeReadOnly volume, float3 goalWorld, in AgentProfile profile, int maxRangeVoxels)
        {
            var goalRaw = volume.WorldToVoxel(goalWorld);
            if (!TraversalRules.TrySnapToNearestPassable(in volume, goalRaw, in profile, 2, out var goalVoxel))
            {
                return;
            }

            var queue = new NativeQueue<int3>(Allocator.Temp);
            var keys = new NativeList<long>(256, Allocator.Temp);
            try
            {
                var goalKey = VoxelGridCoord.PackKey(goalVoxel);
                _integrationField.Add(goalKey, 0f);
                _flowVectors.Add(goalKey, float3.zero);
                queue.Enqueue(goalVoxel);
                keys.Add(goalKey);

                var maxRangeSq = maxRangeVoxels * maxRangeVoxels;

                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();
                    var currentKey = VoxelGridCoord.PackKey(current);
                    var currentCost = _integrationField[currentKey];

                    if (profile.Mode == LocomotionMode.Ground)
                    {
                        for (var dz = -1; dz <= 1; dz++)
                        {
                            for (var dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dz == 0)
                                {
                                    continue;
                                }

                                if (!TraversalRules.TryFindGroundNeighbor(in volume, current, dx, dz, in profile, out var next, out var stepCost))
                                {
                                    continue;
                                }

                                TryRelax(next, current, goalVoxel, maxRangeSq, currentCost + stepCost, ref queue, ref keys);
                            }
                        }
                    }
                    else
                    {
                        var fromCell = volume.GetCell(current);
                        for (var dz = -1; dz <= 1; dz++)
                        {
                            for (var dy = -1; dy <= 1; dy++)
                            {
                                for (var dx = -1; dx <= 1; dx++)
                                {
                                    if (dx == 0 && dy == 0 && dz == 0)
                                    {
                                        continue;
                                    }

                                    var delta = new int3(dx, dy, dz);
                                    float stepCost;
                                    var ok = profile.Mode == LocomotionMode.Air ? TraversalRules.CanStepAir(in volume, current, delta, in profile, out stepCost) : TraversalRules.CanStepSurface(in volume, current, in fromCell, delta, in profile, out stepCost);
                                    if (!ok)
                                    {
                                        continue;
                                    }

                                    TryRelax(current + delta, current, goalVoxel, maxRangeSq, currentCost + stepCost, ref queue, ref keys);
                                }
                            }
                        }
                    }
                }
            }
            finally
            {
                queue.Dispose();
                keys.Dispose();
            }
        }

        private void TryRelax(int3 next, int3 towards, int3 goalVoxel, int maxRangeSq, float newCost, ref NativeQueue<int3> queue, ref NativeList<long> keys)
        {
            var diff = next - goalVoxel;
            if (math.dot(diff, diff) > maxRangeSq)
            {
                return;
            }

            var nextKey = VoxelGridCoord.PackKey(next);
            if (_integrationField.TryGetValue(nextKey, out var existing))
            {
                if (newCost >= existing)
                {
                    return;
                }

                _integrationField[nextKey] = newCost;
                _flowVectors[nextKey] = math.normalizesafe((float3)(towards - next), float3.zero);
                queue.Enqueue(next);
            }
            else
            {
                _integrationField.Add(nextKey, newCost);
                _flowVectors.Add(nextKey, math.normalizesafe((float3)(towards - next), float3.zero));
                keys.Add(nextKey);
                queue.Enqueue(next);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_integrationField.IsCreated)
            {
                _integrationField.Dispose();
            }

            if (_flowVectors.IsCreated)
            {
                _flowVectors.Dispose();
            }
        }
    }
}
