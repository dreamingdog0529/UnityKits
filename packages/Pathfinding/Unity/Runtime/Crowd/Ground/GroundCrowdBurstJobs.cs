using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.Crowd.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Crowd.Ground
{
    // Unmanaged pointer view into an active Ground tile for zero-allocation Burst per-agent sampling and integration.
    internal unsafe struct GroundTileBurstView
    {
        [NativeDisableUnsafePtrRestriction]
        public GroundSpanStatic* Spans;

        [NativeDisableUnsafePtrRestriction]
        public int* ColumnStart;

        [NativeDisableUnsafePtrRestriction]
        public byte* ColumnCount;

        [NativeDisableUnsafePtrRestriction]
        public GroundFlowSlotCell* SlotCells;

        [NativeDisableUnsafePtrRestriction]
        public byte* Density;

        public int SpanCount;
        public byte TileDim;
        public byte HasDynamic;
    }

    internal struct GroundTileExtractionResult
    {
        public int SpanCount;
        public byte MaxLayers;
        public byte IsClearTile;
        public byte LocalIslandCount;
    }

    // Burst parallel extractor for static Ground multi-layer 2.5D tiles + local island BFS (used on destruction and init).
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstExtractGroundTilesBatchJob : IJobParallelFor
    {
        public const int MaxSpansPerTile = 4096;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        [ReadOnly]
        public NativeArray<int2> TargetTiles;

        public AgentProfile Profile;
        public int TileDim;
        public int MinY;
        public int MaxY;
        public int MaxStepVoxels;
        public int MaxDropVoxels;

        [NativeDisableParallelForRestriction]
        public NativeArray<GroundSpanStatic> OutSpans;

        [NativeDisableParallelForRestriction]
        public NativeArray<int> OutColumnStart;

        [NativeDisableParallelForRestriction]
        public NativeArray<byte> OutColumnCount;

        [NativeDisableParallelForRestriction]
        public NativeArray<int> BfsScratchQueue;

        [WriteOnly]
        public NativeArray<GroundTileExtractionResult> OutResults;

        public void Execute(int batchIdx)
        {
            var tileCoord = TargetTiles[batchIdx];
            var originX = tileCoord.x * TileDim;
            var originZ = tileCoord.y * TileDim;
            var tileColumns = TileDim * TileDim;
            var colBase = batchIdx * tileColumns;
            var spanBase = batchIdx * MaxSpansPerTile;

            var spanCount = 0;
            byte maxLayers = 0;
            var isClearTile = true;
            var firstYSet = false;
            short firstY = 0;

            for (var lz = 0; lz < TileDim; lz++)
            {
                var wz = originZ + lz;
                for (var lx = 0; lx < TileDim; lx++)
                {
                    var wx = originX + lx;
                    var colIdx = lz * TileDim + lx;
                    OutColumnStart[colBase + colIdx] = spanCount;
                    byte layerCount = 0;

                    for (var wy = MinY; wy <= MaxY; wy++)
                    {
                        var v = new int3(wx, wy, wz);
                        var cell = Volume.GetCell(v);
                        if ((cell.SurfaceMask & VoxelCell.SurfaceNegY) == 0 || !cell.IsEmpty)
                        {
                            continue;
                        }

                        if (!Profile.AllowsArea(cell.AreaId))
                        {
                            continue;
                        }

                        if (!TraversalRules.IsGroundPassable(in Volume, v, in cell, in Profile))
                        {
                            continue;
                        }

                        if (spanCount >= MaxSpansPerTile)
                        {
                            break;
                        }

                        var areaMult = Profile.GetAreaCostMultiplier(cell.AreaId);
                        var quantizedCost = (byte)math.clamp((int)math.round(areaMult * 10f), 1, 254);
                        if (cell.AreaId != 0 || quantizedCost != 10)
                        {
                            isClearTile = false;
                        }

                        if (!firstYSet)
                        {
                            firstYSet = true;
                            firstY = (short)wy;
                        }
                        else if (wy != firstY)
                        {
                            isClearTile = false;
                        }

                        OutSpans[spanBase + spanCount] = new GroundSpanStatic
                        {
                            Y = (short)wy,
                            ColumnIndex = (ushort)colIdx,
                            LayerIndex = layerCount,
                            AreaId = cell.AreaId,
                            BaseCost = quantizedCost,
                            LocalIslandId = byte.MaxValue,
                            CardinalMask = 0,
                            Pad = 0,
                        };
                        spanCount++;
                        layerCount++;
                        if (layerCount >= 8)
                        {
                            break;
                        }
                    }

                    OutColumnCount[colBase + colIdx] = layerCount;
                    if (layerCount != 1)
                    {
                        isClearTile = false;
                    }

                    if (layerCount > maxLayers)
                    {
                        maxLayers = layerCount;
                    }
                }
            }

            // Label local connected components (islands) inside this tile via flat ring-buffer BFS
            byte islandCount = 0;
            for (var i = 0; i < spanCount; i++)
            {
                if (OutSpans[spanBase + i].LocalIslandId != byte.MaxValue)
                {
                    continue;
                }

                var curIsland = islandCount;
                if (islandCount < 254)
                {
                    islandCount++;
                }

                var sp0 = OutSpans[spanBase + i];
                sp0.LocalIslandId = curIsland;
                OutSpans[spanBase + i] = sp0;

                var qHead = 0;
                var qTail = 0;
                BfsScratchQueue[spanBase + qTail++] = i;

                while (qHead < qTail)
                {
                    var u = BfsScratchQueue[spanBase + qHead++];
                    var uSpan = OutSpans[spanBase + u];
                    var ux = uSpan.ColumnIndex % TileDim;
                    var uz = uSpan.ColumnIndex / TileDim;
                    for (var d = 0; d < 4; d++)
                    {
                        var nx = ux + (d == 0 ? 1 : (d == 1 ? -1 : 0));
                        var nz = uz + (d == 2 ? 1 : (d == 3 ? -1 : 0));
                        if ((uint)nx >= (uint)TileDim || (uint)nz >= (uint)TileDim)
                        {
                            continue;
                        }

                        var nb = FindCompatibleSpanLocal(spanBase, colBase, nx, nz, uSpan.Y);
                        if (nb >= 0 && OutSpans[spanBase + nb].LocalIslandId == byte.MaxValue)
                        {
                            var nbSp = OutSpans[spanBase + nb];
                            nbSp.LocalIslandId = curIsland;
                            OutSpans[spanBase + nb] = nbSp;
                            if (qTail < MaxSpansPerTile)
                            {
                                BfsScratchQueue[spanBase + qTail++] = nb;
                            }
                        }
                    }
                }
            }

            OutResults[batchIdx] = new GroundTileExtractionResult
            {
                SpanCount = spanCount,
                MaxLayers = maxLayers,
                IsClearTile = (byte)(isClearTile ? 1 : 0),
                LocalIslandCount = islandCount,
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int FindCompatibleSpanLocal(int spanBase, int colBase, int lx, int lz, short fromY)
        {
            var col = lz * TileDim + lx;
            var start = OutColumnStart[colBase + col];
            var count = OutColumnCount[colBase + col];
            var bestIdx = -1;
            var bestAbsDy = int.MaxValue;
            for (var k = 0; k < count; k++)
            {
                var idx = start + k;
                var dy = OutSpans[spanBase + idx].Y - fromY;
                // Require symmetric step height so one-way cliff dropoffs never merge elevated decks into lower-floor islands
                if (math.abs(dy) > MaxStepVoxels)
                {
                    continue;
                }

                var absDy = math.abs(dy);
                if (absDy < bestAbsDy)
                {
                    bestAbsDy = absDy;
                    bestIdx = idx;
                }
            }

            return bestIdx;
        }
    }

    // Burst single-pass agent tile request + density stamping (replaces managed per-agent loops).
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal unsafe struct BurstGroundPreStepAndStampJob : IJob
    {
        public int AgentCount;
        public int TileDim;
        public float3 VolumeOrigin;
        public float InvVoxelSize;

        [ReadOnly]
        public NativeArray<float3> Positions;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        [ReadOnly]
        public NativeArray<int> GoalIds;

        [ReadOnly]
        public NativeArray<CrowdGoalRuntime> ActiveGoals;

        [ReadOnly]
        public NativeParallelHashMap<int2, GroundTileBurstView>.ReadOnly TileViews;

        [WriteOnly]
        public NativeArray<int> AssignedGoalSlots;

        public NativeList<int2> OutUniqueTiles;
        public NativeList<byte> OutUniqueTileSlotMasks;
        public NativeList<int2> OutMissingTiles;

        [WriteOnly]
        public NativeArray<int> OutActiveSlotMask;

        public void Execute()
        {
            OutUniqueTiles.Clear();
            OutUniqueTileSlotMasks.Clear();
            OutMissingTiles.Clear();
            var slotMask = 0;
            var seenMap = new NativeParallelHashMap<int2, int>(64, Allocator.Temp);
            try
            {
                for (var i = 0; i < AgentCount; i++)
                {
                    if (ActiveFlags[i] == 0)
                    {
                        continue;
                    }

                    // Resolve goal slot directly in Burst
                    var goalId = GoalIds[i];
                    var slot = CrowdGoalSlotManager.AllGoalsSlot;
                    if (goalId >= 0)
                    {
                        for (var g = 0; g < ActiveGoals.Length; g++)
                        {
                            if (ActiveGoals[g].GoalId == goalId)
                            {
                                slot = ActiveGoals[g].AssignedSlot;
                                break;
                            }
                        }
                    }

                    AssignedGoalSlots[i] = slot;
                    var clampedSlot = math.clamp(slot, 0, CrowdGoalSlotManager.SlotCount - 1);
                    var slotBit = (byte)(1 << clampedSlot);
                    slotMask |= slotBit;

                    var pos = Positions[i];
                    var voxel = (int3)math.floor((pos - VolumeOrigin) * InvVoxelSize);
                    var tile = new int2(FloorDiv(voxel.x, TileDim), FloorDiv(voxel.z, TileDim));
                    if (!seenMap.TryGetValue(tile, out var listIdx))
                    {
                        listIdx = OutUniqueTiles.Length;
                        seenMap.Add(tile, listIdx);
                        OutUniqueTiles.Add(tile);
                        OutUniqueTileSlotMasks.Add(slotBit);
                        if (!TileViews.TryGetValue(tile, out var tvCheck) || tvCheck.HasDynamic == 0)
                        {
                            OutMissingTiles.Add(tile);
                        }
                    }
                    else
                    {
                        OutUniqueTileSlotMasks[listIdx] = (byte)(OutUniqueTileSlotMasks[listIdx] | slotBit);
                    }

                    if (TileViews.TryGetValue(tile, out var view) && view.HasDynamic != 0 && view.SpanCount > 0)
                    {
                        var spanIdx = FindSpanInView(in view, tile, voxel);
                        if (spanIdx >= 0)
                        {
                            var cur = view.Density[spanIdx];
                            if (cur < 250)
                            {
                                view.Density[spanIdx] = (byte)(cur + 4);
                            }
                        }
                    }
                }
            }
            finally
            {
                seenMap.Dispose();
            }

            if (OutActiveSlotMask.Length > 0)
            {
                OutActiveSlotMask[0] = slotMask;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int FindSpanInView(in GroundTileBurstView view, int2 tileCoord, int3 voxel)
        {
            var lx = voxel.x - tileCoord.x * view.TileDim;
            var lz = voxel.z - tileCoord.y * view.TileDim;
            if ((uint)lx >= (uint)view.TileDim || (uint)lz >= (uint)view.TileDim)
            {
                return -1;
            }

            var col = lz * view.TileDim + lx;
            var start = view.ColumnStart[col];
            var count = view.ColumnCount[col];
            if (count == 0)
            {
                return -1;
            }

            if (count == 1)
            {
                return start;
            }

            var bestIdx = start;
            var bestDy = math.abs(view.Spans[start].Y - voxel.y);
            for (var k = 1; k < count; k++)
            {
                var idx = start + k;
                var dy = math.abs(view.Spans[idx].Y - voxel.y);
                if (dy < bestDy)
                {
                    bestDy = dy;
                    bestIdx = idx;
                }
            }

            return bestIdx;
        }
    }

    // Burst parallel Ground flow sampler: Bresenham direct-LOS inside goal tile + same-layer 2x2 bilinear gradient + arrival slowdown.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal unsafe struct BurstGroundSampleFlowJob : IJobParallelFor
    {
        private const float DefaultArrivalRadiusMargin = 0.25f;

        public int TileDim;
        public int MaxStepVoxels;
        public int MaxDropVoxels;
        public float3 VolumeOrigin;
        public float VoxelSize;
        public float InvVoxelSize;
        public byte HasGoals;

        [ReadOnly]
        public NativeArray<CrowdGoalRuntime> ActiveGoals;

        [ReadOnly]
        public NativeParallelHashMap<int2, GroundTileBurstView>.ReadOnly TileViews;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        [ReadOnly]
        public NativeArray<int> GoalIds;

        [ReadOnly]
        public NativeArray<int> AssignedGoalSlots;

        [ReadOnly]
        public NativeArray<float> MaxSpeeds;

        [ReadOnly]
        public NativeArray<float> StoppingDistances;

        public NativeArray<float3> Positions;

        [WriteOnly]
        public NativeArray<float3> DesiredVelocities;

        [WriteOnly]
        public NativeArray<float> DistancesToGoal;

        [WriteOnly]
        public NativeArray<byte> Statuses;

        public void Execute(int index)
        {
            if (ActiveFlags[index] == 0)
            {
                return;
            }

            if (HasGoals == 0)
            {
                DesiredVelocities[index] = float3.zero;
                Statuses[index] = (byte)CrowdAgentStatus.Arrived;
                return;
            }

            var pos = Positions[index];
            var voxel = (int3)math.floor((pos - VolumeOrigin) * InvVoxelSize);
            var tile = new int2(
                BurstGroundPreStepAndStampJob.FloorDiv(voxel.x, TileDim),
                BurstGroundPreStepAndStampJob.FloorDiv(voxel.z, TileDim)
            );

            if (!TileViews.TryGetValue(tile, out var view) || view.HasDynamic == 0 || view.SpanCount == 0)
            {
                DesiredVelocities[index] = float3.zero;
                DistancesToGoal[index] = float.MaxValue;
                Statuses[index] = (byte)CrowdAgentStatus.Unreachable;
                return;
            }

            var spanIdx = BurstGroundPreStepAndStampJob.FindSpanInView(in view, tile, voxel);
            if (spanIdx < 0)
            {
                DesiredVelocities[index] = float3.zero;
                DistancesToGoal[index] = float.MaxValue;
                Statuses[index] = (byte)CrowdAgentStatus.Unreachable;
                return;
            }

            var span = view.Spans[spanIdx];
            var snappedY = VolumeOrigin.y + (span.Y + 0.05f) * VoxelSize;
            if (math.abs(pos.y - snappedY) > 0.02f)
            {
                Positions[index] = new float3(pos.x, math.lerp(pos.y, snappedY, 0.5f), pos.z);
            }

            var slot = math.clamp(AssignedGoalSlots[index], 0, CrowdGoalSlotManager.SlotCount - 1);
            var goalId = GoalIds[index];
            ResolveTargetGoal(goalId, pos, out var targetGoalPos, out var targetGoalRadius);

            // Fast path: direct Bresenham LOS inside the goal tile on uniform unobstructed floor
            float3 flowDir;
            float estDist;
            if (TryDirectGoalLos(in view, tile, pos, voxel, in span, targetGoalPos, out var losDir, out var losDist))
            {
                flowDir = losDir;
                estDist = losDist;
            }
            else
            {
                var slotBase = slot * view.SpanCount;
                var cell = view.SlotCells[slotBase + spanIdx];
                if (cell.IntegrationCost >= BurstGroundTileIntegrateJob.UnreachableCost)
                {
                    DesiredVelocities[index] = float3.zero;
                    DistancesToGoal[index] = float.MaxValue;
                    Statuses[index] = (byte)CrowdAgentStatus.Unreachable;
                    return;
                }

                // Same-layer bilinear gradient interpolation across 2x2 neighboring columns
                var localPos = (pos - VolumeOrigin) * InvVoxelSize;
                var fx = math.clamp(localPos.x - tile.x * TileDim - 0.5f, 0f, TileDim - 1.001f);
                var fz = math.clamp(localPos.z - tile.y * TileDim - 0.5f, 0f, TileDim - 1.001f);
                var x0 = (int)math.floor(fx);
                var z0 = (int)math.floor(fz);
                var tx = fx - x0;
                var tz = fz - z0;

                var raw2 = new float2(cell.FlowX, cell.FlowZ);
                var selfDir = math.normalizesafe(raw2, float2.zero);
                var dirSum = float2.zero;
                var weightSum = 0f;
                SampleCorner(
                    in view,
                    slotBase,
                    x0,
                    z0,
                    span.Y,
                    (1f - tx) * (1f - tz),
                    selfDir,
                    ref dirSum,
                    ref weightSum
                );
                SampleCorner(in view, slotBase, x0 + 1, z0, span.Y, tx * (1f - tz), selfDir, ref dirSum, ref weightSum);
                SampleCorner(in view, slotBase, x0, z0 + 1, span.Y, (1f - tx) * tz, selfDir, ref dirSum, ref weightSum);
                SampleCorner(in view, slotBase, x0 + 1, z0 + 1, span.Y, tx * tz, selfDir, ref dirSum, ref weightSum);

                var dir2 = weightSum > 1e-4f ? math.normalizesafe(dirSum, selfDir) : selfDir;
                flowDir = new float3(dir2.x, 0f, dir2.y);
                estDist = cell.IntegrationCost * 0.1f * VoxelSize;
            }

            if (math.lengthsq(flowDir) <= 1e-4f)
            {
                DesiredVelocities[index] = float3.zero;
                DistancesToGoal[index] = estDist;
                Statuses[index] = (byte)CrowdAgentStatus.Arrived;
                return;
            }

            var actualDistToGoal = math.distance(pos, targetGoalPos);
            var stopRadius = math.max(StoppingDistances[index], targetGoalRadius + DefaultArrivalRadiusMargin);
            DistancesToGoal[index] = math.max(estDist, actualDistToGoal);
            if (actualDistToGoal <= stopRadius)
            {
                DesiredVelocities[index] = float3.zero;
                Statuses[index] = (byte)CrowdAgentStatus.Arrived;
            }
            else
            {
                var speed = MaxSpeeds[index];
                var slowScale = math.saturate((actualDistToGoal - stopRadius) / math.max(0.5f, stopRadius * 2.5f));
                var targetSpeed = math.max(speed * 0.18f, speed * slowScale);
                DesiredVelocities[index] = flowDir * targetSpeed;
                Statuses[index] = (byte)CrowdAgentStatus.Moving;
            }
        }

        private void ResolveTargetGoal(int goalId, float3 pos, out float3 goalPos, out float goalRadius)
        {
            if (goalId >= 0)
            {
                for (var g = 0; g < ActiveGoals.Length; g++)
                {
                    if (ActiveGoals[g].GoalId == goalId)
                    {
                        goalPos = ActiveGoals[g].Position;
                        goalRadius = ActiveGoals[g].Radius;
                        return;
                    }
                }
            }

            var bestIdx = 0;
            var bestDistSq = math.distancesq(pos, ActiveGoals[0].Position);
            for (var g = 1; g < ActiveGoals.Length; g++)
            {
                var dSq = math.distancesq(pos, ActiveGoals[g].Position);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestIdx = g;
                }
            }

            goalPos = ActiveGoals[bestIdx].Position;
            goalRadius = ActiveGoals[bestIdx].Radius;
        }

        private bool TryDirectGoalLos(
            in GroundTileBurstView view,
            int2 startTile,
            float3 worldPos,
            int3 startVoxel,
            in GroundSpanStatic startSpan,
            float3 goalPos,
            out float3 dir,
            out float distMeters
        )
        {
            dir = float3.zero;
            distMeters = 0f;
            var goalVoxel = (int3)math.floor((goalPos - VolumeOrigin) * InvVoxelSize);
            var goalTile = new int2(
                BurstGroundPreStepAndStampJob.FloorDiv(goalVoxel.x, TileDim),
                BurstGroundPreStepAndStampJob.FloorDiv(goalVoxel.z, TileDim)
            );
            if (!math.all(startTile == goalTile))
            {
                return false;
            }

            var sx = startVoxel.x - startTile.x * TileDim;
            var sz = startVoxel.z - startTile.y * TileDim;
            var gx = goalVoxel.x - startTile.x * TileDim;
            var gz = goalVoxel.z - startTile.y * TileDim;
            var steps = math.max(math.abs(gx - sx), math.abs(gz - sz));
            var curY = startSpan.Y;
            var refArea = startSpan.AreaId;

            for (var i = 1; i <= steps; i++)
            {
                var t = i / (float)steps;
                var ix = (int)math.round(math.lerp(sx, gx, t));
                var iz = (int)math.round(math.lerp(sz, gz, t));
                var nb = FindCompatibleSpanInView(in view, ix, iz, curY);
                if (nb < 0 || view.Spans[nb].AreaId != refArea)
                {
                    return false;
                }

                curY = view.Spans[nb].Y;
            }

            // Ensure the LOS endpoint stays on the goal's vertical layer rather than a bridge/overpass deck above or below it
            if (math.abs(curY - goalVoxel.y) > MaxStepVoxels)
            {
                return false;
            }

            var delta = new float3(goalPos.x - worldPos.x, 0f, goalPos.z - worldPos.z);
            distMeters = math.length(delta);
            dir = distMeters > 1e-4f ? delta / distMeters : float3.zero;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SampleCorner(
            in GroundTileBurstView view,
            int slotBase,
            int cx,
            int cz,
            short refY,
            float weight,
            float2 selfDir,
            ref float2 dirSum,
            ref float weightSum
        )
        {
            if (weight <= 1e-4f || (uint)cx >= (uint)TileDim || (uint)cz >= (uint)TileDim)
            {
                return;
            }

            var nb = FindCompatibleSpanInView(in view, cx, cz, refY);
            if (nb < 0)
            {
                return;
            }

            var c = view.SlotCells[slotBase + nb];
            if (c.IntegrationCost >= BurstGroundTileIntegrateJob.UnreachableCost || (c.FlowX == 0 && c.FlowZ == 0))
            {
                return;
            }

            var cDir = math.normalizesafe(new float2(c.FlowX, c.FlowZ), float2.zero);
            // Skip opposing flow directions across pillar/wall watersheds so bilinear blending never cancels into a solid wall
            if (math.lengthsq(selfDir) > 1e-4f && math.dot(cDir, selfDir) < 0.25f)
            {
                return;
            }

            dirSum += cDir * weight;
            weightSum += weight;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int FindCompatibleSpanInView(in GroundTileBurstView view, int lx, int lz, short fromY)
        {
            var col = lz * TileDim + lx;
            var start = view.ColumnStart[col];
            var count = view.ColumnCount[col];
            var bestIdx = -1;
            var bestAbsDy = int.MaxValue;
            for (var k = 0; k < count; k++)
            {
                var idx = start + k;
                var dy = view.Spans[idx].Y - fromY;
                if (dy > MaxStepVoxels || dy < -MaxDropVoxels)
                {
                    continue;
                }

                var absDy = math.abs(dy);
                if (absDy < bestAbsDy)
                {
                    bestAbsDy = absDy;
                    bestIdx = idx;
                }
            }

            return bestIdx;
        }
    }

    // Burst parallel Ground position integrator + ground-layer Y snapping (replaces managed integration loop).
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal unsafe struct BurstGroundIntegrateJob : IJobParallelFor
    {
        public float DeltaTime;
        public int TileDim;
        public int MaxStepVoxels;
        public int MaxDropVoxels;
        public float3 VolumeOrigin;
        public float VoxelSize;
        public float InvVoxelSize;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        [ReadOnly]
        public NativeParallelHashMap<int2, GroundTileBurstView>.ReadOnly TileViews;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        [ReadOnly]
        public NativeArray<float3> SolvedVelocities;

        public NativeArray<float3> Positions;

        [WriteOnly]
        public NativeArray<float3> Velocities;

        public void Execute(int index)
        {
            if (ActiveFlags[index] == 0)
            {
                return;
            }

            var vel = SolvedVelocities[index];
            var oldPos = Positions[index];
            var nextPos = oldPos + vel * DeltaTime;
            var oldV = Volume.WorldToVoxel(oldPos);
            var nextV = Volume.WorldToVoxel(nextPos);
            if (nextV.x != oldV.x || nextV.z != oldV.z)
            {
                if (TryResolveStepTargetY(nextV, oldV.y, out var steppedY))
                {
                    nextPos.y = steppedY;
                }
                else
                {
                    // Slide along single cardinal axis if diagonal step clips a wall or cliff edge
                    var tryX = new float3(nextPos.x, oldPos.y, oldPos.z);
                    var vx = Volume.WorldToVoxel(tryX);
                    var stepYx = oldPos.y;
                    var canSlideX =
                        math.abs(vel.x) > 1e-4f && (vx.x == oldV.x || TryResolveStepTargetY(vx, oldV.y, out stepYx));

                    var tryZ = new float3(oldPos.x, oldPos.y, nextPos.z);
                    var vz = Volume.WorldToVoxel(tryZ);
                    var stepZz = oldPos.y;
                    var canSlideZ =
                        math.abs(vel.z) > 1e-4f && (vz.z == oldV.z || TryResolveStepTargetY(vz, oldV.y, out stepZz));

                    if (canSlideX && (!canSlideZ || math.abs(vel.x) >= math.abs(vel.z)))
                    {
                        nextPos = new float3(tryX.x, stepYx, tryX.z);
                        vel.z = 0f;
                    }
                    else if (canSlideZ)
                    {
                        nextPos = new float3(tryZ.x, stepZz, tryZ.z);
                        vel.x = 0f;
                    }
                    else
                    {
                        nextPos = oldPos;
                        vel = float3.zero;
                    }
                }
            }

            Positions[index] = nextPos;
            Velocities[index] = vel;
        }

        private bool TryResolveStepTargetY(int3 targetVoxel, int fromY, out float targetY)
        {
            var nextTile = new int2(
                BurstGroundPreStepAndStampJob.FloorDiv(targetVoxel.x, TileDim),
                BurstGroundPreStepAndStampJob.FloorDiv(targetVoxel.z, TileDim)
            );
            if (TileViews.TryGetValue(nextTile, out var view) && view.SpanCount > 0)
            {
                var lx = targetVoxel.x - nextTile.x * view.TileDim;
                var lz = targetVoxel.z - nextTile.y * view.TileDim;
                if ((uint)lx < (uint)view.TileDim && (uint)lz < (uint)view.TileDim)
                {
                    var col = lz * view.TileDim + lx;
                    var start = view.ColumnStart[col];
                    var count = view.ColumnCount[col];
                    var bestIdx = -1;
                    var bestAbsDy = int.MaxValue;
                    for (var k = 0; k < count; k++)
                    {
                        var idx = start + k;
                        var dy = view.Spans[idx].Y - fromY;
                        if (dy > MaxStepVoxels || dy < -MaxDropVoxels)
                        {
                            continue;
                        }

                        var absDy = math.abs(dy);
                        if (absDy < bestAbsDy)
                        {
                            bestAbsDy = absDy;
                            bestIdx = idx;
                        }
                    }

                    if (bestIdx >= 0)
                    {
                        targetY = VolumeOrigin.y + (view.Spans[bestIdx].Y + 0.05f) * VoxelSize;
                        return true;
                    }
                }
            }

            targetY = VolumeOrigin.y + (fromY + 0.05f) * VoxelSize;
            return false;
        }
    }

    // Burst job updating Ground portal congestion EMA from live border-span densities in a single cache-friendly pass.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal unsafe struct BurstGroundPortalEmaJob : IJob
    {
        private const float MultiplierChangeThreshold = 0.05f;

        public NativeArray<GroundPortal> Portals;

        [ReadOnly]
        public NativeParallelHashMap<int2, GroundTileBurstView>.ReadOnly TileViews;

        public float EmaAlpha;
        public float ThresholdRho0;
        public float SlopeK;
        public float MaxMultiplier;

        [WriteOnly]
        public NativeArray<byte> OutAnyChanged;

        public void Execute()
        {
            byte anyChanged = 0;
            for (var i = 0; i < Portals.Length; i++)
            {
                var p = Portals[i];
                if (p.CanCrossAtoB == 0 && p.CanCrossBtoA == 0)
                {
                    continue;
                }

                var traffic = p.AgentCountThisFrame;
                if (
                    TileViews.TryGetValue(p.TileA, out var viewA)
                    && viewA.HasDynamic != 0
                    && viewA.Density != null
                    && (uint)p.SpanIndexA < (uint)viewA.SpanCount
                )
                {
                    traffic += viewA.Density[p.SpanIndexA] >> 2;
                }

                if (
                    TileViews.TryGetValue(p.TileB, out var viewB)
                    && viewB.HasDynamic != 0
                    && viewB.Density != null
                    && (uint)p.SpanIndexB < (uint)viewB.SpanCount
                )
                {
                    traffic += viewB.Density[p.SpanIndexB] >> 2;
                }

                var oldMult = p.CostMultiplier;
                var instDensity = traffic / math.max(1.0f, p.WidthMeters);
                p.CongestionEma = (1f - EmaAlpha) * p.CongestionEma + EmaAlpha * instDensity;
                var excess = math.max(0f, p.CongestionEma - ThresholdRho0);
                p.CostMultiplier = math.min(MaxMultiplier, 1f + SlopeK * excess * excess);
                if (math.abs(p.CostMultiplier - oldMult) > MultiplierChangeThreshold)
                {
                    anyChanged = 1;
                }

                p.AgentCountThisFrame = 0;
                Portals[i] = p;
            }

            if (OutAnyChanged.Length > 0)
            {
                OutAnyChanged[0] = anyChanged;
            }
        }
    }

    // Burst parallel density halving across only active stamped Ground tiles.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal unsafe struct BurstGroundDecayDensityJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<int2> TargetTiles;

        [ReadOnly]
        public NativeParallelHashMap<int2, GroundTileBurstView>.ReadOnly TileViews;

        [WriteOnly]
        public NativeArray<byte> OutMaxDensity;

        public void Execute(int index)
        {
            var tile = TargetTiles[index];
            if (!TileViews.TryGetValue(tile, out var view) || view.HasDynamic == 0 || view.Density == null)
            {
                OutMaxDensity[index] = 0;
                return;
            }

            byte maxD = 0;
            var count = view.SpanCount;
            var density = view.Density;
            for (var i = 0; i < count; i++)
            {
                var d = (byte)(density[i] >> 1);
                density[i] = d;
                if (d > maxD)
                {
                    maxD = d;
                }
            }

            OutMaxDensity[index] = maxD;
        }
    }

    internal struct GroundTileIntegrateTask
    {
        public GroundTileBurstView TileView;
        public int SlotIndex;
        public int SeedStart;
        public int SeedCount;
        public int ScratchSlotIndex;
        public byte IsClearTile;
    }

    // Parallel multi-slot Ground tile Dial integration sharing CrowdScratchPool across all CPU cores.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal unsafe struct BurstGroundTileIntegrateBatchJob : IJobParallelFor
    {
        public int TileDim;
        public int MaxStepVoxels;
        public int MaxDropVoxels;

        [ReadOnly]
        public NativeArray<GroundTileIntegrateTask> Tasks;

        [ReadOnly]
        public NativeArray<GroundTileSeed> AllSeeds;

        [NativeDisableParallelForRestriction]
        public NativeArray<byte> ScratchPoolRaw;

        public void Execute(int taskIndex)
        {
            var task = Tasks[taskIndex];
            var view = task.TileView;
            var spanCount = view.SpanCount;
            if (spanCount <= 0 || view.SlotCells == null)
            {
                return;
            }

            var slotCells = view.SlotCells + task.SlotIndex * spanCount;
            for (var i = 0; i < spanCount; i++)
            {
                slotCells[i] = new GroundFlowSlotCell
                {
                    IntegrationCost = BurstGroundTileIntegrateJob.UnreachableCost,
                    FlowX = 0,
                    FlowZ = 0,
                };
            }

            if (task.SeedCount <= 0)
            {
                return;
            }

            var rawPtr = (byte*)ScratchPoolRaw.GetUnsafePtr();
            var scratchPtr = rawPtr + task.ScratchSlotIndex * CrowdScratchPool.BytesPerSlot;
            var queue = CrowdDialQueuePtr.Initialize(scratchPtr, spanCount);
            var spans = view.Spans;
            var minSeedCost = int.MaxValue;
            var seedEnd = task.SeedStart + task.SeedCount;
            ulong primaryMask0 = 0ul,
                primaryMask1 = 0ul,
                primaryMask2 = 0ul,
                primaryMask3 = 0ul;

            for (var i = task.SeedStart; i < seedEnd; i++)
            {
                var seed = AllSeeds[i];
                if (seed.IsIslandFallback != 0 || (uint)seed.LocalSpanIndex >= (uint)spanCount)
                {
                    continue;
                }

                if (!TryResolveSeedCost(in seed, out var resolvedCost))
                {
                    continue;
                }

                SetIslandBit(
                    spans[seed.LocalSpanIndex].LocalIslandId,
                    ref primaryMask0,
                    ref primaryMask1,
                    ref primaryMask2,
                    ref primaryMask3
                );

                if (resolvedCost < slotCells[seed.LocalSpanIndex].IntegrationCost)
                {
                    slotCells[seed.LocalSpanIndex] = new GroundFlowSlotCell
                    {
                        IntegrationCost = resolvedCost,
                        FlowX = 0,
                        FlowZ = 0,
                    };
                    queue.PushOrDecrease(seed.LocalSpanIndex, resolvedCost);
                    if (resolvedCost < minSeedCost)
                    {
                        minSeedCost = resolvedCost;
                    }
                }
            }

            var resolvedAfterPortal0 = primaryMask0;
            var resolvedAfterPortal1 = primaryMask1;
            var resolvedAfterPortal2 = primaryMask2;
            var resolvedAfterPortal3 = primaryMask3;
            for (var i = task.SeedStart; i < seedEnd; i++)
            {
                var seed = AllSeeds[i];
                if (seed.IsIslandFallback != 1 || (uint)seed.LocalSpanIndex >= (uint)spanCount)
                {
                    continue;
                }

                var li = spans[seed.LocalSpanIndex].LocalIslandId;
                if (HasIslandBit(li, primaryMask0, primaryMask1, primaryMask2, primaryMask3))
                {
                    continue;
                }

                if (!TryResolveSeedCost(in seed, out var resolvedCost))
                {
                    continue;
                }

                SetIslandBit(
                    li,
                    ref resolvedAfterPortal0,
                    ref resolvedAfterPortal1,
                    ref resolvedAfterPortal2,
                    ref resolvedAfterPortal3
                );
                if (resolvedCost < slotCells[seed.LocalSpanIndex].IntegrationCost)
                {
                    slotCells[seed.LocalSpanIndex] = new GroundFlowSlotCell
                    {
                        IntegrationCost = resolvedCost,
                        FlowX = 0,
                        FlowZ = 0,
                    };
                    queue.PushOrDecrease(seed.LocalSpanIndex, resolvedCost);
                    if (resolvedCost < minSeedCost)
                    {
                        minSeedCost = resolvedCost;
                    }
                }
            }

            // Per-island surrogate activation: seeds resolved on other islands never suppress an unresolved island's surrogate.
            for (var i = task.SeedStart; i < seedEnd; i++)
            {
                var seed = AllSeeds[i];
                if (seed.IsIslandFallback != 2 || (uint)seed.LocalSpanIndex >= (uint)spanCount)
                {
                    continue;
                }

                var li = spans[seed.LocalSpanIndex].LocalIslandId;
                if (
                    HasIslandBit(
                        li,
                        resolvedAfterPortal0,
                        resolvedAfterPortal1,
                        resolvedAfterPortal2,
                        resolvedAfterPortal3
                    )
                )
                {
                    continue;
                }

                if (!TryResolveSeedCost(in seed, out var resolvedCost))
                {
                    continue;
                }

                if (resolvedCost < slotCells[seed.LocalSpanIndex].IntegrationCost)
                {
                    slotCells[seed.LocalSpanIndex] = new GroundFlowSlotCell
                    {
                        IntegrationCost = resolvedCost,
                        FlowX = 0,
                        FlowZ = 0,
                    };
                    queue.PushOrDecrease(seed.LocalSpanIndex, resolvedCost);
                    if (resolvedCost < minSeedCost)
                    {
                        minSeedCost = resolvedCost;
                    }
                }
            }

            if (minSeedCost < int.MaxValue)
            {
                queue.Cursor = minSeedCost & CrowdDialQueuePtr.BucketMask;
            }

            var colStart = view.ColumnStart;
            var colCount = view.ColumnCount;
            var density = view.Density;
            var isClear = task.IsClearTile != 0;

            while (queue.Count > 0)
            {
                var curIdx = queue.PopMin();
                if (curIdx < 0)
                {
                    break;
                }

                var curCost = (int)slotCells[curIdx].IntegrationCost;
                if (curCost >= BurstGroundTileIntegrateJob.UnreachableCost)
                {
                    continue;
                }

                var curSpan = spans[curIdx];
                var cx = curSpan.ColumnIndex % TileDim;
                var cz = curSpan.ColumnIndex / TileDim;

                for (var dz = -1; dz <= 1; dz++)
                {
                    var nz = cz + dz;
                    if ((uint)nz >= (uint)TileDim)
                    {
                        continue;
                    }

                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0)
                        {
                            continue;
                        }

                        var nx = cx + dx;
                        if ((uint)nx >= (uint)TileDim)
                        {
                            continue;
                        }

                        var isDiag = dx != 0 && dz != 0;
                        if (isDiag)
                        {
                            if (
                                FindReverseCompatibleSpan(spans, colStart, colCount, cx + dx, cz, curSpan.Y) < 0
                                || FindReverseCompatibleSpan(spans, colStart, colCount, cx, cz + dz, curSpan.Y) < 0
                            )
                            {
                                continue;
                            }
                        }

                        var nbIdx = FindReverseCompatibleSpan(spans, colStart, colCount, nx, nz, curSpan.Y);
                        if (nbIdx < 0)
                        {
                            continue;
                        }

                        var nbSpan = spans[nbIdx];
                        if (nbSpan.BaseCost >= 255)
                        {
                            continue;
                        }

                        var stepBase = isDiag
                            ? BurstGroundTileIntegrateJob.DiagonalCostBase
                            : BurstGroundTileIntegrateJob.CardinalCostBase;
                        var moveCost = isClear
                            ? stepBase
                            : math.max(1, (stepBase * nbSpan.BaseCost + 5) / 10)
                                + density[nbIdx] * BurstGroundTileIntegrateJob.DensityPenaltyScale;
                        var cand = curCost + moveCost;
                        if (
                            cand < slotCells[nbIdx].IntegrationCost
                            && cand < BurstGroundTileIntegrateJob.UnreachableCost
                        )
                        {
                            var cell = slotCells[nbIdx];
                            cell.IntegrationCost = (ushort)cand;
                            slotCells[nbIdx] = cell;
                            queue.PushOrDecrease(nbIdx, cand);
                        }
                    }
                }
            }

            for (var i = 0; i < spanCount; i++)
            {
                var curCell = slotCells[i];
                if (curCell.IntegrationCost >= BurstGroundTileIntegrateJob.UnreachableCost)
                {
                    continue;
                }

                var curSpan = spans[i];
                var cx = curSpan.ColumnIndex % TileDim;
                var cz = curSpan.ColumnIndex / TileDim;
                var bestSlope = 0f;
                var bestDirSum = float2.zero;

                for (var dz = -1; dz <= 1; dz++)
                {
                    var nz = cz + dz;
                    if ((uint)nz >= (uint)TileDim)
                    {
                        continue;
                    }

                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0)
                        {
                            continue;
                        }

                        var nx = cx + dx;
                        if ((uint)nx >= (uint)TileDim)
                        {
                            continue;
                        }

                        var isDiag = dx != 0 && dz != 0;
                        if (isDiag)
                        {
                            if (
                                FindCompatibleSpan(spans, colStart, colCount, cx + dx, cz, curSpan.Y) < 0
                                || FindCompatibleSpan(spans, colStart, colCount, cx, cz + dz, curSpan.Y) < 0
                            )
                            {
                                continue;
                            }
                        }

                        var nbIdx = FindCompatibleSpan(spans, colStart, colCount, nx, nz, curSpan.Y);
                        if (nbIdx < 0)
                        {
                            continue;
                        }

                        var nbCost = (int)slotCells[nbIdx].IntegrationCost;
                        if (nbCost >= BurstGroundTileIntegrateJob.UnreachableCost)
                        {
                            continue;
                        }

                        var diff = curCell.IntegrationCost - nbCost;
                        if (diff <= 0)
                        {
                            continue;
                        }

                        var invLen = isDiag ? 0.70710678f : 1.0f;
                        var slope = diff * invLen;
                        var dir = new float2(dx * invLen, dz * invLen);
                        if (slope > bestSlope * 1.02f)
                        {
                            bestSlope = slope;
                            bestDirSum = dir;
                        }
                        else if (slope >= bestSlope * 0.98f)
                        {
                            bestDirSum += dir;
                        }
                    }
                }

                var finalDir = math.normalizesafe(bestDirSum, float2.zero);
                curCell.FlowX = (sbyte)math.clamp((int)math.round(finalDir.x * 127f), -127, 127);
                curCell.FlowZ = (sbyte)math.clamp((int)math.round(finalDir.y * 127f), -127, 127);
                slotCells[i] = curCell;
            }

            for (var i = task.SeedStart; i < seedEnd; i++)
            {
                var seed = AllSeeds[i];
                if ((uint)seed.LocalSpanIndex >= (uint)spanCount || (seed.OutwardDirX == 0 && seed.OutwardDirZ == 0))
                {
                    continue;
                }

                if (seed.IsIslandFallback == 1)
                {
                    var li = spans[seed.LocalSpanIndex].LocalIslandId;
                    if (HasIslandBit(li, primaryMask0, primaryMask1, primaryMask2, primaryMask3))
                    {
                        continue;
                    }
                }
                else if (seed.IsIslandFallback == 2)
                {
                    var li = spans[seed.LocalSpanIndex].LocalIslandId;
                    if (
                        HasIslandBit(
                            li,
                            resolvedAfterPortal0,
                            resolvedAfterPortal1,
                            resolvedAfterPortal2,
                            resolvedAfterPortal3
                        )
                    )
                    {
                        continue;
                    }
                }

                if (!TryResolveSeedCost(in seed, out var resolvedCost))
                {
                    continue;
                }

                var cell = slotCells[seed.LocalSpanIndex];
                if (cell.IntegrationCost == resolvedCost)
                {
                    var outDir = math.normalizesafe(new float2(seed.OutwardDirX, seed.OutwardDirZ), float2.zero);
                    cell.FlowX = (sbyte)math.clamp((int)math.round(outDir.x * 127f), -127, 127);
                    cell.FlowZ = (sbyte)math.clamp((int)math.round(outDir.y * 127f), -127, 127);
                    slotCells[seed.LocalSpanIndex] = cell;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SetIslandBit(byte li, ref ulong m0, ref ulong m1, ref ulong m2, ref ulong m3)
        {
            if (li < 64)
            {
                m0 |= 1ul << li;
            }
            else if (li < 128)
            {
                m1 |= 1ul << (li - 64);
            }
            else if (li < 192)
            {
                m2 |= 1ul << (li - 128);
            }
            else
            {
                m3 |= 1ul << (li - 192);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool HasIslandBit(byte li, ulong m0, ulong m1, ulong m2, ulong m3)
        {
            if (li < 64)
            {
                return (m0 & (1ul << li)) != 0ul;
            }

            if (li < 128)
            {
                return (m1 & (1ul << (li - 64))) != 0ul;
            }

            if (li < 192)
            {
                return (m2 & (1ul << (li - 128))) != 0ul;
            }

            return (m3 & (1ul << (li - 192))) != 0ul;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int FindReverseCompatibleSpan(
            GroundSpanStatic* spans,
            int* colStart,
            byte* colCount,
            int colX,
            int colZ,
            short targetY
        )
        {
            var col = colZ * TileDim + colX;
            var start = colStart[col];
            var count = colCount[col];
            var bestIdx = -1;
            var bestAbsDy = int.MaxValue;
            for (var k = 0; k < count; k++)
            {
                var idx = start + k;
                var agentDy = targetY - spans[idx].Y;
                if (agentDy > MaxStepVoxels || agentDy < -MaxDropVoxels)
                {
                    continue;
                }

                var absDy = math.abs(agentDy);
                if (absDy < bestAbsDy)
                {
                    bestAbsDy = absDy;
                    bestIdx = idx;
                }
            }

            return bestIdx;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int FindCompatibleSpan(
            GroundSpanStatic* spans,
            int* colStart,
            byte* colCount,
            int colX,
            int colZ,
            short fromY
        )
        {
            var col = colZ * TileDim + colX;
            var start = colStart[col];
            var count = colCount[col];
            var bestIdx = -1;
            var bestAbsDy = int.MaxValue;
            for (var k = 0; k < count; k++)
            {
                var idx = start + k;
                var dy = spans[idx].Y - fromY;
                if (dy > MaxStepVoxels || dy < -MaxDropVoxels)
                {
                    continue;
                }

                var absDy = math.abs(dy);
                if (absDy < bestAbsDy)
                {
                    bestAbsDy = absDy;
                    bestIdx = idx;
                }
            }

            return bestIdx;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryResolveSeedCost(in GroundTileSeed seed, out ushort resolvedCost)
        {
            if (seed.HasDynamicNeighbor != 0 && seed.NeighborCellPtr != null)
            {
                var exactNbCost = seed.NeighborCellPtr->IntegrationCost;
                if (exactNbCost >= BurstGroundTileIntegrateJob.UnreachableCost)
                {
                    resolvedCost = BurstGroundTileIntegrateJob.UnreachableCost;
                    return false;
                }

                var cand = math.min(
                    BurstGroundTileIntegrateJob.UnreachableCost - 1,
                    (int)exactNbCost + seed.NeighborAddedCost
                );
                resolvedCost = (ushort)cand;
                return true;
            }

            resolvedCost = seed.InitialCost;
            return true;
        }
    }

    // Single-slot sequential Ground tile Dial integration executed asynchronously on one worker thread.
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal unsafe struct BurstGroundTileIntegrateSequenceJob : IJob
    {
        public int TileDim;
        public int MaxStepVoxels;
        public int MaxDropVoxels;

        [ReadOnly]
        public NativeArray<GroundTileIntegrateTask> Tasks;

        [ReadOnly]
        public NativeArray<GroundTileSeed> AllSeeds;

        [NativeDisableParallelForRestriction]
        public NativeArray<byte> ScratchPoolRaw;

        public void Execute()
        {
            var batch = new BurstGroundTileIntegrateBatchJob
            {
                TileDim = TileDim,
                MaxStepVoxels = MaxStepVoxels,
                MaxDropVoxels = MaxDropVoxels,
                Tasks = Tasks,
                AllSeeds = AllSeeds,
                ScratchPoolRaw = ScratchPoolRaw,
            };
            for (var i = 0; i < Tasks.Length; i++)
            {
                batch.Execute(i);
            }
        }
    }
}
