using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.AStar.Internal
{
    internal struct PendingQuery
    {
        public int SlotIndex;
        public uint Generation;
        public float3 Start;
        public float3 Goal;
        public AgentProfile Profile;
    }

    internal struct BatchQueryResult
    {
        public int SlotIndex;
        public uint Generation;
        public PathStatus Status;
        public int WaypointCount;
        public int ExpandedNodes;
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal unsafe struct BatchPathfindingJob : IJobParallelForDefer
    {
        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        [ReadOnly]
        public NativeArray<PendingQuery> Queries;

        public int MaxNodeExpansions;
        public int MaxWaypointsPerPath;

        [NativeDisableParallelForRestriction]
        public NativeArray<ThreadScratchSlot> ScratchSlots;

        [NativeDisableParallelForRestriction]
        public NativeArray<PathWaypoint> WaypointBuffer;

        [NativeDisableParallelForRestriction]
        public NativeArray<BatchQueryResult> Results;

        [NativeSetThreadIndex]
        private int _threadIndex;

        public void Execute(int index)
        {
            var query = Queries[index];
            var slotIdx = math.clamp(_threadIndex, 0, ScratchSlots.Length - 1);
            var scratchPtr = (ThreadScratchSlot*)ScratchSlots.GetUnsafePtr() + slotIdx;
            ref var scratch = ref *scratchPtr;

            var status = SolveWithScratch(
                in Volume,
                query.Start,
                query.Goal,
                in query.Profile,
                MaxNodeExpansions,
                ref scratch,
                out var expanded
            );

            var count = math.min(scratch.OutWaypoints.Length, MaxWaypointsPerPath);
            var writeBase = index * MaxWaypointsPerPath;
            for (var i = 0; i < count; i++)
            {
                WaypointBuffer[writeBase + i] = scratch.OutWaypoints[i];
            }

            Results[index] = new BatchQueryResult
            {
                SlotIndex = query.SlotIndex,
                Generation = query.Generation,
                Status = status,
                WaypointCount = count,
                ExpandedNodes = expanded,
            };
        }

        internal static PathStatus SolveWithScratch(
            in VoxelVolumeReadOnly volume,
            float3 startWorld,
            float3 goalWorld,
            in AgentProfile profile,
            int maxNodeExpansions,
            ref ThreadScratchSlot scratch,
            out int expandedNodes
        )
        {
            scratch.Clear();
            expandedNodes = 0;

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
                scratch.RawPath.Add(startVoxel);
                SmoothWithScratch(in volume, in profile, ref scratch);
                return PathStatus.Complete;
            }

            var startKey = VoxelMathUnity.PackKey(startVoxel);
            var goalKey = VoxelMathUnity.PackKey(goalVoxel);
            var hScale = volume.VoxelSize * profile.MinAreaCostMultiplier;
            var startH = math.length((float3)(goalVoxel - startVoxel)) * hScale;

            scratch.Records.Add(
                startKey,
                new AStarNodeRecord
                {
                    GScore = 0f,
                    ParentKey = startKey,
                    Closed = 0,
                }
            );
            HeapPush(ref scratch.OpenHeap, new AStarHeapNode { Key = startKey, FScore = startH });

            var bestKey = startKey;
            var bestH = startH;
            var budget = math.max(1, maxNodeExpansions);

            while (scratch.OpenHeap.Length > 0)
            {
                var currentNode = HeapPop(ref scratch.OpenHeap);
                var currentKey = currentNode.Key;

                if (!scratch.Records.TryGetValue(currentKey, out var currentRecord) || currentRecord.Closed != 0)
                {
                    continue;
                }

                currentRecord.Closed = 1;
                scratch.Records[currentKey] = currentRecord;

                if (currentKey == goalKey)
                {
                    ReconstructRawPath(in scratch.Records, startKey, goalKey, ref scratch.RawPath);
                    SmoothWithScratch(in volume, in profile, ref scratch);
                    return PathStatus.Complete;
                }

                expandedNodes++;
                if (expandedNodes >= budget)
                {
                    if (bestKey != startKey)
                    {
                        ReconstructRawPath(in scratch.Records, startKey, bestKey, ref scratch.RawPath);
                        SmoothWithScratch(in volume, in profile, ref scratch);
                    }

                    return PathStatus.BudgetExceeded;
                }

                var currentCoord = VoxelMathUnity.UnpackKey(currentKey);
                var currentH = math.length((float3)(goalVoxel - currentCoord)) * hScale;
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
                            in profile,
                            ref scratch
                        );
                        break;
                    case LocomotionMode.Surface:
                        ExpandSurface(
                            in volume,
                            currentCoord,
                            currentKey,
                            currentRecord.GScore,
                            goalVoxel,
                            in profile,
                            ref scratch
                        );
                        break;
                    case LocomotionMode.Ground:
                        ExpandGround(
                            in volume,
                            currentCoord,
                            currentKey,
                            currentRecord.GScore,
                            goalVoxel,
                            in profile,
                            ref scratch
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
            in AgentProfile profile,
            ref ThreadScratchSlot scratch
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

                        Relax(
                            current + delta,
                            currentKey,
                            currentG + stepCost,
                            goal,
                            volume.VoxelSize * profile.MinAreaCostMultiplier,
                            ref scratch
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
            in AgentProfile profile,
            ref ThreadScratchSlot scratch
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

                        Relax(
                            current + delta,
                            currentKey,
                            currentG + stepCost,
                            goal,
                            volume.VoxelSize * profile.MinAreaCostMultiplier,
                            ref scratch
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
            in AgentProfile profile,
            ref ThreadScratchSlot scratch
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

                    Relax(
                        nextCoord,
                        currentKey,
                        currentG + stepCost,
                        goal,
                        volume.VoxelSize * profile.MinAreaCostMultiplier,
                        ref scratch
                    );
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Relax(
            int3 nextCoord,
            long parentKey,
            float tentativeG,
            int3 goal,
            float voxelSize,
            ref ThreadScratchSlot scratch
        )
        {
            var nextKey = VoxelMathUnity.PackKey(nextCoord);
            if (scratch.Records.TryGetValue(nextKey, out var existing))
            {
                if (existing.Closed != 0 || tentativeG >= existing.GScore)
                {
                    return;
                }

                existing.GScore = tentativeG;
                existing.ParentKey = parentKey;
                scratch.Records[nextKey] = existing;
            }
            else
            {
                scratch.Records.Add(
                    nextKey,
                    new AStarNodeRecord
                    {
                        GScore = tentativeG,
                        ParentKey = parentKey,
                        Closed = 0,
                    }
                );
            }

            var f = tentativeG + math.length((float3)(goal - nextCoord)) * voxelSize;
            HeapPush(ref scratch.OpenHeap, new AStarHeapNode { Key = nextKey, FScore = f });
        }

        private static void ReconstructRawPath(
            in UnsafeHashMap<long, AStarNodeRecord> records,
            long startKey,
            long endKey,
            ref UnsafeList<int3> rawPath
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

        internal static void SmoothWithScratch(
            in VoxelVolumeReadOnly volume,
            in AgentProfile profile,
            ref ThreadScratchSlot scratch
        )
        {
            scratch.OutWaypoints.Clear();
            if (scratch.RawPath.Length == 0)
            {
                return;
            }

            if (scratch.RawPath.Length == 1 || profile.Smoothing == PathSmoothingMode.None)
            {
                for (var i = 0; i < scratch.RawPath.Length; i++)
                {
                    AddWaypoint(in volume, scratch.RawPath[i], profile.Mode, ref scratch.OutWaypoints);
                }

                return;
            }

            if (profile.Mode == LocomotionMode.Air)
            {
                scratch.SmoothTemp.Clear();
                var anchor = 0;
                scratch.SmoothTemp.Add(scratch.RawPath[0]);
                while (anchor < scratch.RawPath.Length - 1)
                {
                    var furthest = anchor + 1;
                    for (var test = scratch.RawPath.Length - 1; test > anchor + 1; test--)
                    {
                        var maxSegCost = ComputeSegmentMaxCost(in volume, in scratch.RawPath, anchor, test, in profile);
                        if (
                            PathSmoother.HasLineOfSightAir(
                                in volume,
                                scratch.RawPath[anchor],
                                scratch.RawPath[test],
                                in profile,
                                maxSegCost
                            )
                        )
                        {
                            furthest = test;
                            break;
                        }
                    }

                    scratch.SmoothTemp.Add(scratch.RawPath[furthest]);
                    anchor = furthest;
                }

                for (var i = 0; i < scratch.SmoothTemp.Length; i++)
                {
                    AddWaypoint(in volume, scratch.SmoothTemp[i], LocomotionMode.Air, ref scratch.OutWaypoints);
                }

                return;
            }

            // Ground / Surface: preserve anchors, normal transitions, and area transitions without temporary allocator usage
            var prev = scratch.RawPath[0];
            AddWaypoint(in volume, prev, profile.Mode, ref scratch.OutWaypoints);
            for (var i = 1; i < scratch.RawPath.Length - 1; i++)
            {
                var curr = scratch.RawPath[i];
                var next = scratch.RawPath[i + 1];
                var d1 = curr - prev;
                var d2 = next - curr;
                var currCell = volume.GetCell(curr);
                var prevCell = volume.GetCell(prev);
                var n1 = TraversalRules.GetSurfaceNormal(in prevCell, profile.Mode);
                var n2 = TraversalRules.GetSurfaceNormal(in currCell, profile.Mode);

                if (!math.all(d1 == d2) || math.dot(n1, n2) < 0.96f || prevCell.AreaId != currCell.AreaId)
                {
                    AddWaypoint(in volume, curr, profile.Mode, ref scratch.OutWaypoints);
                    prev = curr;
                }
            }

            AddWaypoint(in volume, scratch.RawPath[scratch.RawPath.Length - 1], profile.Mode, ref scratch.OutWaypoints);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float ComputeSegmentMaxCost(
            in VoxelVolumeReadOnly volume,
            in UnsafeList<int3> rawPath,
            int fromIdx,
            int toIdx,
            in AgentProfile profile
        )
        {
            var maxCost = 0f;
            for (var i = fromIdx; i <= toIdx; i++)
            {
                var c = volume.GetCell(rawPath[i]);
                var m = profile.GetAreaCostMultiplier(c.AreaId);
                if (m > maxCost)
                {
                    maxCost = m;
                }
            }

            return maxCost;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void AddWaypoint(
            in VoxelVolumeReadOnly volume,
            int3 coord,
            LocomotionMode mode,
            ref UnsafeList<PathWaypoint> output
        )
        {
            var cell = volume.GetCell(coord);
            output.Add(
                new PathWaypoint(
                    volume.VoxelCenterToWorld(coord).ToNavVec3(),
                    TraversalRules.GetSurfaceNormal(in cell, mode).ToNavVec3(),
                    cell.AreaId
                )
            );
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void HeapPush(ref UnsafeList<AStarHeapNode> heap, AStarHeapNode node)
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
        private static AStarHeapNode HeapPop(ref UnsafeList<AStarHeapNode> heap)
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
}
