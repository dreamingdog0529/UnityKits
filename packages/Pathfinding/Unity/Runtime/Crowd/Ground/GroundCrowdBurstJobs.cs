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
        public NativeList<int2> OutMissingTiles;

        public void Execute()
        {
            OutUniqueTiles.Clear();
            OutMissingTiles.Clear();
            var seenSet = new NativeParallelHashSet<int2>(64, Allocator.Temp);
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

                    var pos = Positions[i];
                    var voxel = (int3)math.floor((pos - VolumeOrigin) * InvVoxelSize);
                    var tile = new int2(FloorDiv(voxel.x, TileDim), FloorDiv(voxel.z, TileDim));
                    if (seenSet.Add(tile))
                    {
                        OutUniqueTiles.Add(tile);
                        if (!TileViews.TryGetValue(tile, out var tvCheck) || tvCheck.HasDynamic == 0)
                        {
                            OutMissingTiles.Add(tile);
                        }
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
                seenSet.Dispose();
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
            var snappedY = VolumeOrigin.y + span.Y * VoxelSize;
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

                var dirSum = float2.zero;
                var weightSum = 0f;
                SampleCorner(in view, slotBase, x0, z0, span.Y, (1f - tx) * (1f - tz), ref dirSum, ref weightSum);
                SampleCorner(in view, slotBase, x0 + 1, z0, span.Y, tx * (1f - tz), ref dirSum, ref weightSum);
                SampleCorner(in view, slotBase, x0, z0 + 1, span.Y, (1f - tx) * tz, ref dirSum, ref weightSum);
                SampleCorner(in view, slotBase, x0 + 1, z0 + 1, span.Y, tx * tz, ref dirSum, ref weightSum);

                var raw2 = new float2(cell.FlowX, cell.FlowZ);
                var dir2 = weightSum > 1e-4f ? math.normalizesafe(dirSum, raw2) : math.normalizesafe(raw2, float2.zero);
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

            var stopRadius = math.max(StoppingDistances[index], targetGoalRadius + DefaultArrivalRadiusMargin);
            DistancesToGoal[index] = estDist;
            if (estDist <= stopRadius)
            {
                DesiredVelocities[index] = float3.zero;
                Statuses[index] = (byte)CrowdAgentStatus.Arrived;
            }
            else
            {
                var speed = MaxSpeeds[index];
                var slowScale = math.saturate((estDist - stopRadius) / math.max(0.5f, stopRadius));
                var targetSpeed = math.max(speed * 0.35f, speed * slowScale);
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

            dirSum += math.normalizesafe(new float2(c.FlowX, c.FlowZ), float2.zero) * weight;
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
                var nextTile = new int2(
                    BurstGroundPreStepAndStampJob.FloorDiv(nextV.x, TileDim),
                    BurstGroundPreStepAndStampJob.FloorDiv(nextV.z, TileDim)
                );
                if (TileViews.TryGetValue(nextTile, out var view) && view.SpanCount > 0)
                {
                    var sIdx = BurstGroundPreStepAndStampJob.FindSpanInView(in view, nextTile, nextV);
                    if (sIdx >= 0)
                    {
                        nextPos.y = VolumeOrigin.y + view.Spans[sIdx].Y * VoxelSize;
                    }
                    else if (!Volume.IsVoxelInBounds(nextV) || Volume.GetCell(nextV).IsSolid)
                    {
                        nextPos = oldPos;
                        vel = float3.zero;
                    }
                }
                else if (!Volume.IsVoxelInBounds(nextV) || Volume.GetCell(nextV).IsSolid)
                {
                    nextPos = oldPos;
                    vel = float3.zero;
                }
            }

            Positions[index] = nextPos;
            Velocities[index] = vel;
        }
    }
}
