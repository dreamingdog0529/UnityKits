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

            var totalWaypoints = scratch.OutWaypoints.Length;
            var count = math.min(totalWaypoints, MaxWaypointsPerPath);
            if (status == PathStatus.Complete && totalWaypoints > MaxWaypointsPerPath)
            {
                status = PathStatus.Partial;
            }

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
                scratch.RawPath.Add(startVoxel);
                SmoothWithScratch(in volume, in profile, ref scratch);
                return PathStatus.Complete;
            }

            var startKey = VoxelMathUnity.PackKey(startVoxel);
            var goalKey = VoxelMathUnity.PackKey(goalVoxel);
            var hScale = DirectAStarSolver.ComputeHeuristicScale(volume.VoxelSize, in profile);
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
                            hScale,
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
                            hScale,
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
                            hScale,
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
            float hScale,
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

                        Relax(current + delta, currentKey, currentG + stepCost, goal, hScale, ref scratch);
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

                        Relax(current + delta, currentKey, currentG + stepCost, goal, hScale, ref scratch);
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

                    Relax(nextCoord, currentKey, currentG + stepCost, goal, hScale, ref scratch);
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

                if (
                    profile.Smoothing == PathSmoothingMode.StringPullAndCurve
                    && scratch.SmoothTemp.Length >= 3
                    && profile.TurnRadius > 0f
                )
                {
                    AppendCurvedAirWaypointsScratch(
                        in volume,
                        in scratch.SmoothTemp,
                        in profile,
                        ref scratch.OutWaypoints
                    );
                }
                else
                {
                    for (var i = 0; i < scratch.SmoothTemp.Length; i++)
                    {
                        AddWaypoint(in volume, scratch.SmoothTemp[i], LocomotionMode.Air, ref scratch.OutWaypoints);
                    }
                }

                return;
            }

            if (profile.Mode == LocomotionMode.Ground)
            {
                var anchor = 0;
                AddWaypoint(in volume, scratch.RawPath[0], LocomotionMode.Ground, ref scratch.OutWaypoints);

                while (anchor < scratch.RawPath.Length - 1)
                {
                    var furthest = anchor + 1;
                    for (var test = scratch.RawPath.Length - 1; test > anchor + 1; test--)
                    {
                        var maxSegCost = ComputeSegmentMaxCost(in volume, in scratch.RawPath, anchor, test, in profile);
                        if (
                            PathSmoother.HasLineOfSightGround(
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

                    AddWaypoint(in volume, scratch.RawPath[furthest], LocomotionMode.Ground, ref scratch.OutWaypoints);
                    anchor = furthest;
                }

                return;
            }

            if (profile.Mode == LocomotionMode.Surface)
            {
                const float samePlaneDot = 0.96f;
                var segStart = 0;
                AddWaypoint(in volume, scratch.RawPath[0], LocomotionMode.Surface, ref scratch.OutWaypoints);

                while (segStart < scratch.RawPath.Length - 1)
                {
                    var startCell = volume.GetCell(scratch.RawPath[segStart]);
                    var startNormal = TraversalRules.GetSurfaceNormal(in startCell, LocomotionMode.Surface);

                    var segEnd = segStart + 1;
                    while (segEnd < scratch.RawPath.Length - 1)
                    {
                        var currCell = volume.GetCell(scratch.RawPath[segEnd]);
                        var currNormal = TraversalRules.GetSurfaceNormal(in currCell, LocomotionMode.Surface);
                        if (math.dot(startNormal, currNormal) < samePlaneDot)
                        {
                            break;
                        }

                        segEnd++;
                    }

                    var anchor = segStart;
                    while (anchor < segEnd)
                    {
                        var furthest = anchor + 1;
                        for (var test = segEnd; test > anchor + 1; test--)
                        {
                            var maxSegCost = ComputeSegmentMaxCost(
                                in volume,
                                in scratch.RawPath,
                                anchor,
                                test,
                                in profile
                            );
                            if (
                                PathSmoother.HasLineOfSightSurface(
                                    in volume,
                                    scratch.RawPath[anchor],
                                    scratch.RawPath[test],
                                    startNormal,
                                    samePlaneDot,
                                    in profile,
                                    maxSegCost
                                )
                            )
                            {
                                furthest = test;
                                break;
                            }
                        }

                        AddWaypoint(
                            in volume,
                            scratch.RawPath[furthest],
                            LocomotionMode.Surface,
                            ref scratch.OutWaypoints
                        );
                        anchor = furthest;
                    }

                    segStart = segEnd;
                }

                return;
            }

            for (var i = 0; i < scratch.RawPath.Length; i++)
            {
                AddWaypoint(in volume, scratch.RawPath[i], profile.Mode, ref scratch.OutWaypoints);
            }
        }

        private static void AppendCurvedAirWaypointsScratch(
            in VoxelVolumeReadOnly volume,
            in UnsafeList<int3> controlVoxels,
            in AgentProfile profile,
            ref UnsafeList<PathWaypoint> output
        )
        {
            var firstCell = volume.GetCell(controlVoxels[0]);
            output.Add(
                new PathWaypoint(
                    volume.VoxelCenterToWorld(controlVoxels[0]).ToNavVec3(),
                    NavVec3.Zero,
                    firstCell.AreaId
                )
            );

            for (var i = 1; i < controlVoxels.Length - 1; i++)
            {
                var pPrev = volume.VoxelCenterToWorld(controlVoxels[i - 1]);
                var pCurr = volume.VoxelCenterToWorld(controlVoxels[i]);
                var pNext = volume.VoxelCenterToWorld(controlVoxels[i + 1]);

                var vIn = pCurr - pPrev;
                var vOut = pNext - pCurr;
                var lenIn = math.length(vIn);
                var lenOut = math.length(vOut);

                if (lenIn < 1e-4f || lenOut < 1e-4f)
                {
                    var cell = volume.GetCell(controlVoxels[i]);
                    output.Add(new PathWaypoint(pCurr.ToNavVec3(), NavVec3.Zero, cell.AreaId));
                    continue;
                }

                var maxCornerCost = math.max(
                    profile.GetAreaCostMultiplier(volume.GetCell(controlVoxels[i - 1]).AreaId),
                    math.max(
                        profile.GetAreaCostMultiplier(volume.GetCell(controlVoxels[i]).AreaId),
                        profile.GetAreaCostMultiplier(volume.GetCell(controlVoxels[i + 1]).AreaId)
                    )
                );

                var trim = math.min(profile.TurnRadius, math.min(lenIn, lenOut) * 0.4f);
                var a = pCurr - (vIn / lenIn) * trim;
                var b = pCurr + (vOut / lenOut) * trim;

                var subSamples = PathSmoother.ComputeAirCurveSubSamples(a, pCurr, b, volume.VoxelSize);
                var allClear = true;
                for (var s = 0; s <= subSamples; s++)
                {
                    var t = s / (float)subSamples;
                    var omt = 1f - t;
                    var pt = omt * omt * a + 2f * omt * t * pCurr + t * t * b;
                    var vCoord = volume.WorldToVoxel(pt);
                    var c = volume.GetCell(vCoord);
                    if (
                        !TraversalRules.IsAirPassable(in c, in profile, volume.VoxelSize)
                        || profile.GetAreaCostMultiplier(c.AreaId) > maxCornerCost + 1e-4f
                    )
                    {
                        allClear = false;
                        break;
                    }
                }

                if (allClear)
                {
                    for (var s = 0; s <= subSamples; s++)
                    {
                        var t = s / (float)subSamples;
                        var omt = 1f - t;
                        var pt = omt * omt * a + 2f * omt * t * pCurr + t * t * b;
                        var c = volume.GetCell(volume.WorldToVoxel(pt));
                        output.Add(new PathWaypoint(pt.ToNavVec3(), NavVec3.Zero, c.AreaId));
                    }
                }
                else
                {
                    var cell = volume.GetCell(controlVoxels[i]);
                    output.Add(new PathWaypoint(pCurr.ToNavVec3(), NavVec3.Zero, cell.AreaId));
                }
            }

            var lastVoxel = controlVoxels[controlVoxels.Length - 1];
            var lastCell = volume.GetCell(lastVoxel);
            output.Add(
                new PathWaypoint(volume.VoxelCenterToWorld(lastVoxel).ToNavVec3(), NavVec3.Zero, lastCell.AreaId)
            );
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
            var minCost = float.MaxValue;
            for (var i = fromIdx; i <= toIdx; i++)
            {
                var c = volume.GetCell(rawPath[i]);
                var m = profile.GetAreaCostMultiplier(c.AreaId);
                if (m < minCost)
                {
                    minCost = m;
                }
            }

            return minCost == float.MaxValue ? 0f : minCost;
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
