using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.AStar.Internal
{
    internal static class HpaAStarSolver
    {
        public static PathStatus SolveWithChannel(
            in VoxelVolumeReadOnly volume,
            HpaPortalGraph portalGraph,
            float3 startWorld,
            float3 goalWorld,
            in AgentProfile profile,
            int maxNodeExpansions,
            List<PathWaypoint> destination,
            out int expandedNodes
        )
        {
            destination.Clear();
            expandedNodes = 0;

            if (!math.all(math.isfinite(startWorld)) || !math.all(math.isfinite(goalWorld)))
            {
                return PathStatus.Unreachable;
            }

            var startRaw = volume.WorldToVoxel(startWorld);
            var goalRaw = volume.WorldToVoxel(goalWorld);

            if (
                !TraversalRules.TrySnapToNearestPassable(in volume, startRaw, in profile, 2, out var startVoxel)
                || !TraversalRules.TrySnapToNearestPassable(in volume, goalRaw, in profile, 2, out var goalVoxel)
            )
            {
                return PathStatus.Unreachable;
            }

            var channel = portalGraph.ChannelScratch;
            var hasChannel = portalGraph.TryFindChannel(in volume, startVoxel, goalVoxel, in profile, channel);

            var openHeap = new NativeList<AStarHeapNode>(256, Allocator.Temp);
            var records = new NativeHashMap<long, AStarNodeRecord>(1024, Allocator.Temp);
            var rawPath = new NativeList<int3>(256, Allocator.Temp);
            var outWaypoints = new NativeList<PathWaypoint>(256, Allocator.Temp);
            var allowedChunks = new NativeHashSet<int3>(math.max(4, channel.Count), Allocator.Temp);

            try
            {
                if (hasChannel)
                {
                    foreach (var c in channel)
                    {
                        allowedChunks.Add(c);
                    }
                }

                var status = hasChannel
                    ? SolveConstrained(
                        in volume,
                        startVoxel,
                        goalVoxel,
                        in profile,
                        maxNodeExpansions,
                        in allowedChunks,
                        ref openHeap,
                        ref records,
                        ref rawPath,
                        ref outWaypoints,
                        out expandedNodes
                    )
                    : DirectAStarSolver.Solve(
                        in volume,
                        startWorld,
                        goalWorld,
                        in profile,
                        maxNodeExpansions,
                        ref openHeap,
                        ref records,
                        ref rawPath,
                        ref outWaypoints,
                        out expandedNodes
                    );

                // If channel refinement couldn't connect (e.g., narrow intra-chunk wall), fall back to direct A*
                if (hasChannel && status == PathStatus.Unreachable)
                {
                    status = DirectAStarSolver.Solve(
                        in volume,
                        startWorld,
                        goalWorld,
                        in profile,
                        maxNodeExpansions,
                        ref openHeap,
                        ref records,
                        ref rawPath,
                        ref outWaypoints,
                        out var fallbackExpanded
                    );
                    expandedNodes += fallbackExpanded;
                }

                for (var i = 0; i < outWaypoints.Length; i++)
                {
                    destination.Add(outWaypoints[i]);
                }

                return status;
            }
            finally
            {
                openHeap.Dispose();
                records.Dispose();
                rawPath.Dispose();
                outWaypoints.Dispose();
                allowedChunks.Dispose();
            }
        }

        private static PathStatus SolveConstrained(
            in VoxelVolumeReadOnly volume,
            int3 startVoxel,
            int3 goalVoxel,
            in AgentProfile profile,
            int maxNodeExpansions,
            in NativeHashSet<int3> allowedChunks,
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

            if (math.all(startVoxel == goalVoxel))
            {
                rawPath.Add(startVoxel);
                PathSmoother.Smooth(in volume, in rawPath, in profile, ref outWaypoints);
                return PathStatus.Complete;
            }

            var startKey = VoxelMathUnity.PackKey(startVoxel);
            var goalKey = VoxelMathUnity.PackKey(goalVoxel);
            var hScale = DirectAStarSolver.ComputeHeuristicScale(volume.VoxelSize, in profile);
            var startH = math.length((float3)(goalVoxel - startVoxel)) * hScale;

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
                    return PathStatus.BudgetExceeded;
                }

                var currentCoord = VoxelMathUnity.UnpackKey(currentKey);
                switch (profile.Mode)
                {
                    case LocomotionMode.Air:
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
                                    var next = currentCoord + delta;
                                    if (
                                        !allowedChunks.Contains(VoxelMathUnity.VoxelToChunk(next))
                                        || !TraversalRules.CanStepAir(
                                            in volume,
                                            currentCoord,
                                            delta,
                                            in profile,
                                            out var cost
                                        )
                                    )
                                    {
                                        continue;
                                    }

                                    Relax(
                                        next,
                                        currentKey,
                                        currentRecord.GScore + cost,
                                        goalVoxel,
                                        hScale,
                                        ref openHeap,
                                        ref records
                                    );
                                }
                            }
                        }

                        break;

                    case LocomotionMode.Surface:
                    {
                        var fromCell = volume.GetCell(currentCoord);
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
                                    var next = currentCoord + delta;
                                    if (
                                        !allowedChunks.Contains(VoxelMathUnity.VoxelToChunk(next))
                                        || !TraversalRules.CanStepSurface(
                                            in volume,
                                            currentCoord,
                                            in fromCell,
                                            delta,
                                            in profile,
                                            out var cost
                                        )
                                    )
                                    {
                                        continue;
                                    }

                                    Relax(
                                        next,
                                        currentKey,
                                        currentRecord.GScore + cost,
                                        goalVoxel,
                                        hScale,
                                        ref openHeap,
                                        ref records
                                    );
                                }
                            }
                        }

                        break;
                    }

                    case LocomotionMode.Ground:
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
                                        currentCoord,
                                        dx,
                                        dz,
                                        in profile,
                                        out var next,
                                        out var cost
                                    ) || !allowedChunks.Contains(VoxelMathUnity.VoxelToChunk(next))
                                )
                                {
                                    continue;
                                }

                                Relax(
                                    next,
                                    currentKey,
                                    currentRecord.GScore + cost,
                                    goalVoxel,
                                    hScale,
                                    ref openHeap,
                                    ref records
                                );
                            }
                        }

                        break;
                }
            }

            return PathStatus.Unreachable;
        }

        private static void Relax(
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

            var f = tentativeG + math.length((float3)(goal - nextCoord)) * voxelSize;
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
}
