using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.AStar
{
    public sealed class VoxelFlowField : IFlowField
    {
        private struct FlowHeapNode
        {
            public int3 Coord;
            public float Cost;
        }

        private NativeHashMap<long, float> _integrationField;
        private NativeHashMap<long, float3> _flowVectors;
        private readonly float3 _origin;
        private readonly float _voxelSize;
        private readonly float _invVoxelSize;
        private bool _disposed;

        public float3 GoalWorld { get; }
        NavVec3 IFlowField.GoalWorld => GoalWorld.ToNavVec3();
        public LocomotionMode Mode { get; }
        public int CoveredVoxelCount => _integrationField.IsCreated ? _integrationField.Count : 0;

        internal VoxelFlowField(
            in VoxelVolumeReadOnly volume,
            float3 goalWorld,
            in AgentProfile profile,
            int maxRangeVoxels
        )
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

        bool IFlowField.TrySampleDirection(NavVec3 worldPosition, out NavVec3 direction)
        {
            if (TrySampleDirection(worldPosition.ToFloat3(), out float3 d))
            {
                direction = d.ToNavVec3();
                return true;
            }

            direction = NavVec3.Zero;
            return false;
        }

        public bool TrySampleDirection(float3 worldPosition, out float3 direction)
        {
            if (_disposed)
            {
                direction = float3.zero;
                return false;
            }

            var v = VoxelMathUnity.WorldToVoxel(worldPosition, _origin, _invVoxelSize);
            return _flowVectors.TryGetValue(VoxelMathUnity.PackKey(v), out direction);
        }

        public bool TrySampleCost(NavVec3 worldPosition, out float cost) =>
            TrySampleCost(worldPosition.ToFloat3(), out cost);

        public bool TrySampleCost(float3 worldPosition, out float cost)
        {
            if (_disposed)
            {
                cost = float.MaxValue;
                return false;
            }

            var v = VoxelMathUnity.WorldToVoxel(worldPosition, _origin, _invVoxelSize);
            return _integrationField.TryGetValue(VoxelMathUnity.PackKey(v), out cost);
        }

        private void Build(in VoxelVolumeReadOnly volume, float3 goalWorld, in AgentProfile profile, int maxRangeVoxels)
        {
            var goalRaw = volume.WorldToVoxel(goalWorld);
            if (!TraversalRules.TrySnapToNearestPassable(in volume, goalRaw, in profile, 2, out var goalVoxel))
            {
                return;
            }

            var openHeap = new NativeList<FlowHeapNode>(256, Allocator.Temp);
            try
            {
                var goalKey = VoxelMathUnity.PackKey(goalVoxel);
                _integrationField.Add(goalKey, 0f);
                _flowVectors.Add(goalKey, float3.zero);
                HeapPush(ref openHeap, new FlowHeapNode { Coord = goalVoxel, Cost = 0f });

                var maxRangeSq = maxRangeVoxels * maxRangeVoxels;

                while (openHeap.Length > 0)
                {
                    var node = HeapPop(ref openHeap);
                    var current = node.Coord;
                    var currentKey = VoxelMathUnity.PackKey(current);
                    if (
                        !_integrationField.TryGetValue(currentKey, out var currentCost)
                        || node.Cost > currentCost + 1e-5f
                    )
                    {
                        continue;
                    }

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

                                if (
                                    !TraversalRules.TryFindGroundNeighbor(
                                        in volume,
                                        current,
                                        dx,
                                        dz,
                                        in profile,
                                        out var next,
                                        out var stepCost
                                    )
                                )
                                {
                                    continue;
                                }

                                TryRelax(next, current, goalVoxel, maxRangeSq, currentCost + stepCost, ref openHeap);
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
                                    var ok =
                                        profile.Mode == LocomotionMode.Air
                                            ? TraversalRules.CanStepAir(
                                                in volume,
                                                current,
                                                delta,
                                                in profile,
                                                out stepCost
                                            )
                                            : TraversalRules.CanStepSurface(
                                                in volume,
                                                current,
                                                in fromCell,
                                                delta,
                                                in profile,
                                                out stepCost
                                            );
                                    if (!ok)
                                    {
                                        continue;
                                    }

                                    TryRelax(
                                        current + delta,
                                        current,
                                        goalVoxel,
                                        maxRangeSq,
                                        currentCost + stepCost,
                                        ref openHeap
                                    );
                                }
                            }
                        }
                    }
                }
            }
            finally
            {
                openHeap.Dispose();
            }
        }

        private void TryRelax(
            int3 next,
            int3 towards,
            int3 goalVoxel,
            int maxRangeSq,
            float newCost,
            ref NativeList<FlowHeapNode> openHeap
        )
        {
            var diff = next - goalVoxel;
            if (math.dot(diff, diff) > maxRangeSq)
            {
                return;
            }

            var nextKey = VoxelMathUnity.PackKey(next);
            if (_integrationField.TryGetValue(nextKey, out var existing))
            {
                if (newCost >= existing)
                {
                    return;
                }

                _integrationField[nextKey] = newCost;
                _flowVectors[nextKey] = math.normalizesafe((float3)(towards - next), float3.zero);
                HeapPush(ref openHeap, new FlowHeapNode { Coord = next, Cost = newCost });
            }
            else
            {
                _integrationField.Add(nextKey, newCost);
                _flowVectors.Add(nextKey, math.normalizesafe((float3)(towards - next), float3.zero));
                HeapPush(ref openHeap, new FlowHeapNode { Coord = next, Cost = newCost });
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void HeapPush(ref NativeList<FlowHeapNode> heap, FlowHeapNode node)
        {
            heap.Add(node);
            var i = heap.Length - 1;
            while (i > 0)
            {
                var parent = (i - 1) >> 1;
                if (heap[parent].Cost <= heap[i].Cost)
                {
                    break;
                }

                var tmp = heap[parent];
                heap[parent] = heap[i];
                heap[i] = tmp;
                i = parent;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static FlowHeapNode HeapPop(ref NativeList<FlowHeapNode> heap)
        {
            var top = heap[0];
            var lastIdx = heap.Length - 1;
            var last = heap[lastIdx];
            heap.RemoveAt(lastIdx);

            if (lastIdx > 0)
            {
                heap[0] = last;
                var i = 0;
                var count = heap.Length;
                while (true)
                {
                    var left = (i << 1) + 1;
                    if (left >= count)
                    {
                        break;
                    }

                    var right = left + 1;
                    var smallest = right < count && heap[right].Cost < heap[left].Cost ? right : left;
                    if (heap[i].Cost <= heap[smallest].Cost)
                    {
                        break;
                    }

                    var tmp = heap[i];
                    heap[i] = heap[smallest];
                    heap[smallest] = tmp;
                    i = smallest;
                }
            }

            return top;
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
