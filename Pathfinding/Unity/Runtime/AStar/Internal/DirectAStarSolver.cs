using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.AStar.Internal
{
    internal struct AStarHeapNode
    {
        public long Key;
        public float FScore;
    }

    internal struct AStarNodeRecord
    {
        public float GScore;
        public long ParentKey;
        public byte Closed;
    }

    internal static class DirectAStarSolver
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float ComputeHeuristicScale(float voxelSize, in AgentProfile profile)
        {
            var hScale = voxelSize * profile.MinAreaCostMultiplier;
            if (profile.Mode == LocomotionMode.Air)
            {
                hScale *= math.min(1f, profile.VerticalCostMultiplier);
            }
            else if (profile.Mode == LocomotionMode.Surface)
            {
                hScale *= math.min(1f, profile.WallCostMultiplier);
            }

            return hScale;
        }

        public static PathStatus Solve(
            in VoxelVolumeReadOnly volume,
            float3 startWorld,
            float3 goalWorld,
            in AgentProfile profile,
            int maxNodeExpansions,
            ref NativeList<AStarHeapNode> openHeap,
            ref NativeHashMap<long, AStarNodeRecord> records,
            ref NativeList<int3> rawPath,
            ref NativeList<PathWaypoint> outWaypoints,
            out int expandedNodes
        )
        {
            openHeap.Clear();
            records.Clear();
            rawPath.Clear();
            outWaypoints.Clear();
            expandedNodes = 0;

            if (!math.all(math.isfinite(startWorld)) || !math.all(math.isfinite(goalWorld)))
            {
                return PathStatus.Unreachable;
            }

            var startVoxelRaw = volume.WorldToVoxel(startWorld);
            var goalVoxelRaw = volume.WorldToVoxel(goalWorld);

            if (!TraversalRules.TrySnapToNearestPassable(in volume, startVoxelRaw, in profile, 2, out var startVoxel))
            {
                return PathStatus.Unreachable;
            }

            if (!TraversalRules.TrySnapToNearestPassable(in volume, goalVoxelRaw, in profile, 2, out var goalVoxel))
            {
                return PathStatus.Unreachable;
            }

            if (math.all(startVoxel == goalVoxel))
            {
                rawPath.Add(startVoxel);
                PathSmoother.Smooth(in volume, in rawPath, in profile, ref outWaypoints);
                return PathStatus.Complete;
            }

            var startKey = VoxelMathUnity.PackKey(startVoxel);
            var goalKey = VoxelMathUnity.PackKey(goalVoxel);
            var hScale = ComputeHeuristicScale(volume.VoxelSize, in profile);
            var startH = Heuristic(startVoxel, goalVoxel, hScale);

            records.Add(
                startKey,
                new AStarNodeRecord
                {
                    GScore = 0f,
                    ParentKey = startKey,
                    Closed = 0,
                }
            );
            HeapPush(ref openHeap, new AStarHeapNode { Key = startKey, FScore = startH });

            var bestKey = startKey;
            var bestH = startH;
            var budget = math.max(1, maxNodeExpansions);

            while (openHeap.Length > 0)
            {
                var currentNode = HeapPop(ref openHeap);
                var currentKey = currentNode.Key;

                if (!records.TryGetValue(currentKey, out var currentRecord) || currentRecord.Closed != 0)
                {
                    continue;
                }

                currentRecord.Closed = 1;
                records[currentKey] = currentRecord;

                if (currentKey == goalKey)
                {
                    ReconstructRawPath(in records, startKey, goalKey, ref rawPath);
                    PathSmoother.Smooth(in volume, in rawPath, in profile, ref outWaypoints);
                    return PathStatus.Complete;
                }

                expandedNodes++;
                if (expandedNodes >= budget)
                {
                    if (bestKey != startKey)
                    {
                        ReconstructRawPath(in records, startKey, bestKey, ref rawPath);
                        PathSmoother.Smooth(in volume, in rawPath, in profile, ref outWaypoints);
                    }

                    return PathStatus.BudgetExceeded;
                }

                var currentCoord = VoxelMathUnity.UnpackKey(currentKey);
                var currentH = Heuristic(currentCoord, goalVoxel, hScale);
                if (currentH < bestH)
                {
                    bestH = currentH;
                    bestKey = currentKey;
                }

                switch (profile.Mode)
                {
                    case LocomotionMode.Air:
                        ExpandAir(
                            in volume,
                            currentCoord,
                            currentKey,
                            currentRecord.GScore,
                            goalVoxel,
                            hScale,
                            in profile,
                            ref openHeap,
                            ref records
                        );
                        break;
                    case LocomotionMode.Surface:
                        ExpandSurface(
                            in volume,
                            currentCoord,
                            currentKey,
                            currentRecord.GScore,
                            goalVoxel,
                            hScale,
                            in profile,
                            ref openHeap,
                            ref records
                        );
                        break;
                    case LocomotionMode.Ground:
                        ExpandGround(
                            in volume,
                            currentCoord,
                            currentKey,
                            currentRecord.GScore,
                            goalVoxel,
                            hScale,
                            in profile,
                            ref openHeap,
                            ref records
                        );
                        break;
                }
            }

            return PathStatus.Unreachable;
        }

        private static void ExpandAir(
            in VoxelVolumeReadOnly volume,
            int3 current,
            long currentKey,
            float currentG,
            int3 goal,
            float hScale,
            in AgentProfile profile,
            ref NativeList<AStarHeapNode> openHeap,
            ref NativeHashMap<long, AStarNodeRecord> records
        )
        {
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
                        if (!TraversalRules.CanStepAir(in volume, current, delta, in profile, out var stepCost))
                        {
                            continue;
                        }

                        RelaxNeighbor(
                            current + delta,
                            currentKey,
                            currentG + stepCost,
                            goal,
                            hScale,
                            ref openHeap,
                            ref records
                        );
                    }
                }
            }
        }

        private static void ExpandSurface(
            in VoxelVolumeReadOnly volume,
            int3 current,
            long currentKey,
            float currentG,
            int3 goal,
            float hScale,
            in AgentProfile profile,
            ref NativeList<AStarHeapNode> openHeap,
            ref NativeHashMap<long, AStarNodeRecord> records
        )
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
                        if (
                            !TraversalRules.CanStepSurface(
                                in volume,
                                current,
                                in fromCell,
                                delta,
                                in profile,
                                out var stepCost
                            )
                        )
                        {
                            continue;
                        }

                        RelaxNeighbor(
                            current + delta,
                            currentKey,
                            currentG + stepCost,
                            goal,
                            hScale,
                            ref openHeap,
                            ref records
                        );
                    }
                }
            }
        }

        private static void ExpandGround(
            in VoxelVolumeReadOnly volume,
            int3 current,
            long currentKey,
            float currentG,
            int3 goal,
            float hScale,
            in AgentProfile profile,
            ref NativeList<AStarHeapNode> openHeap,
            ref NativeHashMap<long, AStarNodeRecord> records
        )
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
                            out var nextCoord,
                            out var stepCost
                        )
                    )
                    {
                        continue;
                    }

                    RelaxNeighbor(nextCoord, currentKey, currentG + stepCost, goal, hScale, ref openHeap, ref records);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void RelaxNeighbor(
            int3 nextCoord,
            long parentKey,
            float tentativeG,
            int3 goal,
            float voxelSize,
            ref NativeList<AStarHeapNode> openHeap,
            ref NativeHashMap<long, AStarNodeRecord> records
        )
        {
            var nextKey = VoxelMathUnity.PackKey(nextCoord);
            if (records.TryGetValue(nextKey, out var existing))
            {
                if (existing.Closed != 0 || tentativeG >= existing.GScore)
                {
                    return;
                }

                existing.GScore = tentativeG;
                existing.ParentKey = parentKey;
                records[nextKey] = existing;
            }
            else
            {
                records.Add(
                    nextKey,
                    new AStarNodeRecord
                    {
                        GScore = tentativeG,
                        ParentKey = parentKey,
                        Closed = 0,
                    }
                );
            }

            var f = tentativeG + Heuristic(nextCoord, goal, voxelSize);
            HeapPush(ref openHeap, new AStarHeapNode { Key = nextKey, FScore = f });
        }

        private static void ReconstructRawPath(
            in NativeHashMap<long, AStarNodeRecord> records,
            long startKey,
            long endKey,
            ref NativeList<int3> rawPath
        )
        {
            rawPath.Clear();
            var cursor = endKey;
            var guard = 0;
            while (guard < 65536)
            {
                rawPath.Add(VoxelMathUnity.UnpackKey(cursor));
                if (cursor == startKey)
                {
                    break;
                }

                if (!records.TryGetValue(cursor, out var rec) || rec.ParentKey == cursor)
                {
                    break;
                }

                cursor = rec.ParentKey;
                guard++;
            }

            // Reverse in-place
            var left = 0;
            var right = rawPath.Length - 1;
            while (left < right)
            {
                var tmp = rawPath[left];
                rawPath[left] = rawPath[right];
                rawPath[right] = tmp;
                left++;
                right--;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float Heuristic(int3 a, int3 b, float voxelSize) => math.length((float3)(b - a)) * voxelSize;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void HeapPush(ref NativeList<AStarHeapNode> heap, AStarHeapNode node)
        {
            heap.Add(node);
            var i = heap.Length - 1;
            while (i > 0)
            {
                var parent = (i - 1) >> 1;
                if (heap[parent].FScore <= heap[i].FScore)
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
        private static AStarHeapNode HeapPop(ref NativeList<AStarHeapNode> heap)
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
                    var smallest = right < count && heap[right].FScore < heap[left].FScore ? right : left;
                    if (heap[i].FScore <= heap[smallest].FScore)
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
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct SingleAStarJob : IJob
    {
        public VoxelVolumeReadOnly Volume;
        public float3 Start;
        public float3 Goal;
        public AgentProfile Profile;
        public int MaxNodeExpansions;

        public NativeList<AStarHeapNode> OpenHeap;
        public NativeHashMap<long, AStarNodeRecord> Records;
        public NativeList<int3> RawPath;
        public NativeList<PathWaypoint> OutWaypoints;
        public NativeReference<PathStatus> OutStatus;
        public NativeReference<int> OutExpandedNodes;

        public void Execute()
        {
            OutStatus.Value = DirectAStarSolver.Solve(
                in Volume,
                Start,
                Goal,
                in Profile,
                MaxNodeExpansions,
                ref OpenHeap,
                ref Records,
                ref RawPath,
                ref OutWaypoints,
                out var expanded
            );
            OutExpandedNodes.Value = expanded;
        }
    }
}
