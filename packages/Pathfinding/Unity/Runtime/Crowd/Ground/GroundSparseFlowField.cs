using System;
using System.Collections.Generic;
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
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstGroundTileIntegrateJob : IJob
    {
        public const int CardinalCostBase = 10;
        public const int DiagonalCostBase = 14;
        public const int DensityPenaltyScale = 3;
        public const ushort UnreachableCost = ushort.MaxValue;

        public int TileDim;
        public int MaxStepVoxels;
        public int MaxDropVoxels;
        public int SpanCount;
        public byte IsClearTile;

        [ReadOnly]
        public NativeArray<GroundSpanStatic> Spans;

        [ReadOnly]
        public NativeArray<int> ColumnStart;

        [ReadOnly]
        public NativeArray<byte> ColumnCount;

        [ReadOnly]
        public NativeArray<byte> Density;

        [ReadOnly]
        public NativeArray<GroundTileSeed> Seeds;

        public NativeArray<GroundFlowSlotCell> SlotCells;
        public NativeArray<byte> ScratchSlot;

        public void Execute()
        {
            if (SpanCount <= 0)
            {
                return;
            }

            for (var i = 0; i < SpanCount; i++)
            {
                SlotCells[i] = new GroundFlowSlotCell
                {
                    IntegrationCost = UnreachableCost,
                    FlowX = 0,
                    FlowZ = 0,
                };
            }

            if (Seeds.Length == 0)
            {
                return;
            }

            var headsBytes = CrowdDialQueue.BucketCount * 4;
            var spanBytes = SpanCount * 4;
            var bucketHeads = ScratchSlot.GetSubArray(0, headsBytes).Reinterpret<int>(1);
            var dialPrev = ScratchSlot.GetSubArray(headsBytes, spanBytes).Reinterpret<int>(1);
            var dialNext = ScratchSlot.GetSubArray(headsBytes + spanBytes, spanBytes).Reinterpret<int>(1);
            var dialBucket = ScratchSlot.GetSubArray(headsBytes + spanBytes * 2, spanBytes).Reinterpret<int>(1);
            var queue = CrowdDialQueue.Initialize(bucketHeads, dialPrev, dialNext, dialBucket, SpanCount);
            var minSeedCost = int.MaxValue;
            for (var i = 0; i < Seeds.Length; i++)
            {
                var seed = Seeds[i];
                if ((uint)seed.LocalSpanIndex >= (uint)SpanCount)
                {
                    continue;
                }

                if (seed.InitialCost < SlotCells[seed.LocalSpanIndex].IntegrationCost)
                {
                    SlotCells[seed.LocalSpanIndex] = new GroundFlowSlotCell
                    {
                        IntegrationCost = seed.InitialCost,
                        FlowX = 0,
                        FlowZ = 0,
                    };
                    queue.PushOrDecrease(seed.LocalSpanIndex, seed.InitialCost);
                    if (seed.InitialCost < minSeedCost)
                    {
                        minSeedCost = seed.InitialCost;
                    }
                }
            }

            if (minSeedCost < int.MaxValue)
            {
                queue.Cursor = minSeedCost & CrowdDialQueue.BucketMask;
            }

            // Dial integration over compact multi-layer 2.5D spans (8-connected with vertical step/drop check)
            while (queue.Count > 0)
            {
                var curIdx = queue.PopMin();
                if (curIdx < 0)
                {
                    break;
                }

                var curCost = (int)SlotCells[curIdx].IntegrationCost;
                if (curCost >= UnreachableCost)
                {
                    continue;
                }

                var curSpan = Spans[curIdx];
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
                            // Prevent diagonal corner-cutting across missing cardinal spans
                            if (
                                FindCompatibleSpan(cx + dx, cz, curSpan.Y) < 0
                                || FindCompatibleSpan(cx, cz + dz, curSpan.Y) < 0
                            )
                            {
                                continue;
                            }
                        }

                        var nbIdx = FindCompatibleSpan(nx, nz, curSpan.Y);
                        if (nbIdx < 0)
                        {
                            continue;
                        }

                        var nbSpan = Spans[nbIdx];
                        if (nbSpan.BaseCost >= 255)
                        {
                            continue;
                        }

                        var stepBase = isDiag ? DiagonalCostBase : CardinalCostBase;
                        // In clear tiles BaseCost is uniform 10 and Density is 0; skip dynamic penalty scaling
                        var moveCost =
                            IsClearTile != 0
                                ? stepBase
                                : math.max(1, (stepBase * nbSpan.BaseCost + 5) / 10)
                                    + Density[nbIdx] * DensityPenaltyScale;
                        var cand = curCost + moveCost;
                        if (cand < SlotCells[nbIdx].IntegrationCost && cand < UnreachableCost)
                        {
                            var cell = SlotCells[nbIdx];
                            cell.IntegrationCost = (ushort)cand;
                            SlotCells[nbIdx] = cell;
                            queue.PushOrDecrease(nbIdx, cand);
                        }
                    }
                }
            }

            // Generate per-span flow directions using steepest-descent slope (diff / stepLen) so tile/wall borders never skew diagonally
            for (var i = 0; i < SpanCount; i++)
            {
                var curCell = SlotCells[i];
                if (curCell.IntegrationCost >= UnreachableCost)
                {
                    continue;
                }

                var curSpan = Spans[i];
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
                                FindCompatibleSpan(cx + dx, cz, curSpan.Y) < 0
                                || FindCompatibleSpan(cx, cz + dz, curSpan.Y) < 0
                            )
                            {
                                continue;
                            }
                        }

                        var nbIdx = FindCompatibleSpan(nx, nz, curSpan.Y);
                        if (nbIdx < 0)
                        {
                            continue;
                        }

                        var nbCost = (int)SlotCells[nbIdx].IntegrationCost;
                        if (nbCost >= UnreachableCost)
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
                SlotCells[i] = curCell;
            }

            // Border seed spans whose optimal path exits directly into the upstream neighbor tile must point outward across the seam
            for (var i = 0; i < Seeds.Length; i++)
            {
                var seed = Seeds[i];
                if ((uint)seed.LocalSpanIndex >= (uint)SpanCount || (seed.OutwardDirX == 0 && seed.OutwardDirZ == 0))
                {
                    continue;
                }

                var cell = SlotCells[seed.LocalSpanIndex];
                if (cell.IntegrationCost == seed.InitialCost)
                {
                    var outDir = math.normalizesafe(new float2(seed.OutwardDirX, seed.OutwardDirZ), float2.zero);
                    cell.FlowX = (sbyte)math.clamp((int)math.round(outDir.x * 127f), -127, 127);
                    cell.FlowZ = (sbyte)math.clamp((int)math.round(outDir.y * 127f), -127, 127);
                    SlotCells[seed.LocalSpanIndex] = cell;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int FindCompatibleSpan(int colX, int colZ, short fromY)
        {
            var col = colZ * TileDim + colX;
            var start = ColumnStart[col];
            var count = ColumnCount[col];
            var bestIdx = -1;
            var bestAbsDy = int.MaxValue;
            for (var k = 0; k < count; k++)
            {
                var idx = start + k;
                var dy = Spans[idx].Y - fromY;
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

    internal sealed class GroundSparseFlowField : IDisposable
    {
        public const int DefaultTileDim = 16;
        public const int FallbackTileDim = 32;
        public const float PortalEmaAlpha = 0.20f;
        public const float PortalCongestionThresholdRho0 = 0.60f;
        public const float PortalCongestionSlopeK = 4.0f;
        public const float PortalCongestionMaxMultiplier = 8.0f;
        public const float AgentPortalHoldSeconds = 0.50f;
        public const float AgentPortalSwitchHysteresisRatio = 0.15f;
        public const float SurrogateStage1RadiusMeters = 16.0f;
        public const float SurrogateStage2RadiusMeters = 48.0f;
        private const int SlotCount = CrowdGoalSlotManager.SlotCount;

        private sealed class StaticTileEntry
        {
            public int2 TileCoord;
            public NativeArray<GroundSpanStatic> Spans;
            public NativeArray<int> ColumnStart;
            public NativeArray<byte> ColumnCount;
            public byte MaxLayers;
            public byte IsClearTile;
            public byte LocalIslandCount;
            public uint Version;

            public long StaticBytes =>
                (Spans.IsCreated ? (long)Spans.Length * 10L : 0L)
                + (ColumnStart.IsCreated ? (long)ColumnStart.Length * 4L : 0L)
                + (ColumnCount.IsCreated ? ColumnCount.Length : 0L);

            public void Dispose()
            {
                if (Spans.IsCreated)
                {
                    Spans.Dispose();
                }

                if (ColumnStart.IsCreated)
                {
                    ColumnStart.Dispose();
                }

                if (ColumnCount.IsCreated)
                {
                    ColumnCount.Dispose();
                }
            }
        }

        private sealed class DynamicTileEntry
        {
            public int2 TileCoord;
            public int SpanCount;
            public NativeArray<GroundFlowSlotCell> SlotCells;
            public NativeArray<byte> Density;
            public uint[] IntegratedSlotVersions = new uint[SlotCount];
            public byte HasNonZeroDensity;

            public long DynamicBytes =>
                (SlotCells.IsCreated ? (long)SlotCells.Length * 4L : 0L) + (Density.IsCreated ? Density.Length : 0L);

            public void Dispose()
            {
                if (SlotCells.IsCreated)
                {
                    SlotCells.Dispose();
                }

                if (Density.IsCreated)
                {
                    Density.Dispose();
                }
            }
        }

        private readonly VoxelVolumeData _volume;
        private readonly AgentProfile _profile;
        private readonly CrowdScratchPool _scratchPool;
        private readonly CrowdTierCaps _caps;
        private readonly int _tileDim;
        private readonly int _tileColumns;
        private readonly int _maxStepVoxels;
        private readonly int _maxDropVoxels;

        private readonly Dictionary<int2, StaticTileEntry> _staticTiles = new();
        private readonly Dictionary<int2, DynamicTileEntry> _dynamicTiles = new();
        private readonly CrowdLruPool<int2> _lruPool;
        private readonly List<(int2 Key, int PayloadIndex)> _evictedScratch = new(16);
        private readonly List<GroundPortal> _portals = new(256);
        private readonly Dictionary<(int2 Tile, byte LocalIsland), List<int>> _islandToPortals = new();
        private readonly uint[] _slotInterDijkstraVersions = new uint[SlotCount];
        private NativeParallelHashMap<int2, GroundTileBurstView> _burstTileViews;
        private NativeList<int2> _extractTargetsScratch;
        private NativeList<GroundSpanStatic> _extractSpansScratch;
        private NativeList<int> _extractColStartScratch;
        private NativeList<byte> _extractColCountScratch;
        private NativeList<int> _extractBfsScratch;
        private NativeList<GroundTileExtractionResult> _extractResultsScratch;
        private int _frameCounter;
        private bool _newTileSeenThisFrame;
        private readonly Dictionary<(int2 Tile, byte LocalIsland), int> _globalIslandIds = new();
        private readonly Dictionary<(int2 Tile, byte LocalIsland), ushort>[] _slotIslandDistances = new Dictionary<
            (int2 Tile, byte LocalIsland),
            ushort
        >[SlotCount];
        private readonly Dictionary<(int2 Tile, byte LocalIsland), int>[] _slotBestPortalToGoal = new Dictionary<
            (int2 Tile, byte LocalIsland),
            int
        >[SlotCount];
        private readonly HashSet<int2> _requestedTilesThisFrame = new();
        private readonly List<int2> _rebuildCandidates = new(32);

        private NativeList<GroundTileSeed> _seedScratch;
        private long _totalStaticBytes;
        private uint _portalGraphVersion = 1u;
        private bool _portalsDirty = true;
        private bool _disposed;

        public int TileDim => _tileDim;
        public int MaxStepVoxels => _maxStepVoxels;
        public int MaxDropVoxels => _maxDropVoxels;
        public int StaticTileCount => _staticTiles.Count;
        public int ActiveDynamicTileCount => _lruPool.ActiveCount;
        public int LruEvictionsThisFrame => _lruPool.EvictionsThisFrame;
        public int PortalCount => _portals.Count;
        public NativeParallelHashMap<int2, GroundTileBurstView>.ReadOnly BurstTileViewsReadOnly =>
            _burstTileViews.AsReadOnly();
        public long StaticMemoryBytes => _totalStaticBytes + (long)_portals.Count * 64L;
        public long DynamicMemoryBytes => _lruPool.ActiveBytes;
        public long TotalMemoryBytes => StaticMemoryBytes + DynamicMemoryBytes;

        public GroundSparseFlowField(
            VoxelVolumeData volume,
            in AgentProfile profile,
            CrowdScratchPool scratchPool,
            CrowdTierCaps caps,
            bool use32x32Fallback
        )
        {
            _volume = volume ?? throw new ArgumentNullException(nameof(volume));
            _profile = profile;
            _scratchPool = scratchPool ?? throw new ArgumentNullException(nameof(scratchPool));
            _caps = caps;
            _tileDim = use32x32Fallback ? FallbackTileDim : DefaultTileDim;
            _tileColumns = _tileDim * _tileDim;
            _maxStepVoxels = TraversalRules.ComputeMaxStepVoxels(in _profile, _volume.VoxelSize);
            _maxDropVoxels = TraversalRules.ComputeMaxDropVoxels(in _profile, _volume.VoxelSize);
            _lruPool = new CrowdLruPool<int2>(_caps.GroundMaxLruTiles, _caps.GroundLruMaxBytes);
            _seedScratch = new NativeList<GroundTileSeed>(64, Allocator.Persistent);
            _burstTileViews = new NativeParallelHashMap<int2, GroundTileBurstView>(256, Allocator.Persistent);
            _extractTargetsScratch = new NativeList<int2>(16, Allocator.Persistent);
            _extractSpansScratch = new NativeList<GroundSpanStatic>(
                BurstExtractGroundTilesBatchJob.MaxSpansPerTile * 4,
                Allocator.Persistent
            );
            _extractColStartScratch = new NativeList<int>(_tileColumns * 4, Allocator.Persistent);
            _extractColCountScratch = new NativeList<byte>(_tileColumns * 4, Allocator.Persistent);
            _extractBfsScratch = new NativeList<int>(
                BurstExtractGroundTilesBatchJob.MaxSpansPerTile * 4,
                Allocator.Persistent
            );
            _extractResultsScratch = new NativeList<GroundTileExtractionResult>(16, Allocator.Persistent);
            for (var s = 0; s < SlotCount; s++)
            {
                _slotIslandDistances[s] = new Dictionary<(int2, byte), ushort>(128);
                _slotBestPortalToGoal[s] = new Dictionary<(int2, byte), int>(128);
            }
        }

        public int2 WorldToTile(float3 worldPos)
        {
            var voxel = _volume.AsReadOnly().WorldToVoxel(worldPos);
            return VoxelToTile(voxel);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int2 VoxelToTile(int3 voxel) => new(FloorDiv(voxel.x, _tileDim), FloorDiv(voxel.z, _tileDim));

        public void BuildInitialAllStaticTiles()
        {
            var minV = _volume.MinChunk * VoxelGridCoord.ChunkSize;
            var maxV = (_volume.MaxChunk + new int3(1)) * VoxelGridCoord.ChunkSize - new int3(1);
            var minT = VoxelToTile(minV);
            var maxT = VoxelToTile(maxV);
            _extractTargetsScratch.Clear();
            for (var tz = minT.y; tz <= maxT.y; tz++)
            {
                for (var tx = minT.x; tx <= maxT.x; tx++)
                {
                    _extractTargetsScratch.Add(new int2(tx, tz));
                }
            }

            ExtractStaticTilesBatchBurst(_extractTargetsScratch.AsArray());
            RebuildPortalGraph();
        }

        public void RebuildForChunks(NativeArray<int3> dirtyChunks)
        {
            if (dirtyChunks.Length == 0)
            {
                return;
            }

            _extractTargetsScratch.Clear();
            for (var i = 0; i < dirtyChunks.Length; i++)
            {
                var c = dirtyChunks[i];
                var minV = c * VoxelGridCoord.ChunkSize;
                var maxV = minV + new int3(VoxelGridCoord.ChunkSize - 1);
                var minT = VoxelToTile(minV);
                var maxT = VoxelToTile(maxV);
                for (var tz = minT.y; tz <= maxT.y; tz++)
                {
                    for (var tx = minT.x; tx <= maxT.x; tx++)
                    {
                        var tc = new int2(tx, tz);
                        var dup = false;
                        for (var k = 0; k < _extractTargetsScratch.Length; k++)
                        {
                            if (math.all(_extractTargetsScratch[k] == tc))
                            {
                                dup = true;
                                break;
                            }
                        }

                        if (!dup)
                        {
                            _extractTargetsScratch.Add(tc);
                        }
                    }
                }
            }

            ExtractStaticTilesBatchBurst(_extractTargetsScratch.AsArray());
            for (var i = 0; i < _extractTargetsScratch.Length; i++)
            {
                var tileCoord = _extractTargetsScratch[i];
                if (_dynamicTiles.TryGetValue(tileCoord, out var dyn))
                {
                    // Invalidate cached dynamic flow for rebuilt tile
                    _lruPool.Remove(tileCoord, out _);
                    dyn.Dispose();
                    _dynamicTiles.Remove(tileCoord);
                }

                if (_staticTiles.TryGetValue(tileCoord, out var st))
                {
                    UpdateBurstTileView(tileCoord, st, null);
                }
            }

            _portalsDirty = true;
            _portalGraphVersion++;
        }

        public void BeginFrame()
        {
            _frameCounter++;
            _newTileSeenThisFrame = false;
            _lruPool.ResetFrameEvictions();
            _requestedTilesThisFrame.Clear();
            for (var i = 0; i < _portals.Count; i++)
            {
                var p = _portals[i];
                p.AgentCountThisFrame = 0;
                _portals[i] = p;
            }
        }

        public void RequestTileActive(int2 tileCoord)
        {
            if (!_staticTiles.ContainsKey(tileCoord))
            {
                ExtractStaticTile(tileCoord);
                _newTileSeenThisFrame = true;
            }

            _requestedTilesThisFrame.Add(tileCoord);
            if (_dynamicTiles.ContainsKey(tileCoord))
            {
                _lruPool.TryGetAndTouch(tileCoord, out _);
            }
            else
            {
                _newTileSeenThisFrame = true;
            }
        }

        public void StampAgentDensity(float3 worldPos)
        {
            var voxel = _volume.AsReadOnly().WorldToVoxel(worldPos);
            var tileCoord = VoxelToTile(voxel);
            if (
                !_staticTiles.TryGetValue(tileCoord, out var st)
                || !_dynamicTiles.TryGetValue(tileCoord, out var dyn)
                || st.Spans.Length == 0
            )
            {
                return;
            }

            var spanIdx = FindSpanInStaticTile(st, voxel);
            if (spanIdx < 0)
            {
                return;
            }

            var cur = dyn.Density[spanIdx];
            if (cur < 250)
            {
                dyn.Density[spanIdx] = (byte)(cur + 4);
                dyn.HasNonZeroDensity = 1;
            }

            // Track agents crossing border columns for portal capacity EMA
            var lx = voxel.x - tileCoord.x * _tileDim;
            var lz = voxel.z - tileCoord.y * _tileDim;
            if (lx == 0 || lx == _tileDim - 1 || lz == 0 || lz == _tileDim - 1)
            {
                var key = (tileCoord, st.Spans[spanIdx].LocalIslandId);
                if (_islandToPortals.TryGetValue(key, out var pList))
                {
                    for (var i = 0; i < pList.Count; i++)
                    {
                        var pid = pList[i];
                        var portal = _portals[pid];
                        if (math.distancesq(worldPos, portal.WorldMidpoint) <= 9.0f)
                        {
                            portal.AgentCountThisFrame++;
                            _portals[pid] = portal;
                            break;
                        }
                    }
                }
            }
        }

        public void DecayDensitiesAndUpdatePortalEma()
        {
            foreach (var kvp in _dynamicTiles)
            {
                var dyn = kvp.Value;
                if (dyn.HasNonZeroDensity == 0)
                {
                    continue;
                }

                byte any = 0;
                for (var i = 0; i < dyn.Density.Length; i++)
                {
                    var decayed = (byte)(dyn.Density[i] >> 1);
                    dyn.Density[i] = decayed;
                    any |= decayed;
                }

                dyn.HasNonZeroDensity = any != 0 ? (byte)1 : (byte)0;
            }

            var anyMultiplierChanged = false;
            for (var i = 0; i < _portals.Count; i++)
            {
                var p = _portals[i];
                var oldMult = p.CostMultiplier;
                var instDensity = p.AgentCountThisFrame / math.max(1.0f, p.WidthMeters);
                p.CongestionEma = (1f - PortalEmaAlpha) * p.CongestionEma + PortalEmaAlpha * instDensity;
                var excess = math.max(0f, p.CongestionEma - PortalCongestionThresholdRho0);
                p.CostMultiplier = math.min(
                    PortalCongestionMaxMultiplier,
                    1f + PortalCongestionSlopeK * excess * excess
                );
                if (math.abs(p.CostMultiplier - oldMult) > 0.05f)
                {
                    anyMultiplierChanged = true;
                }

                _portals[i] = p;
            }

            if (anyMultiplierChanged)
            {
                _portalGraphVersion++;
            }
        }

        public void UpdateFields(
            CrowdGoalSlotManager goalManager,
            int tileRebuildBudget,
            bool allowAmortizedDensityRefresh = true
        )
        {
            if (_portalsDirty)
            {
                RebuildPortalGraph();
                Array.Clear(_slotInterDijkstraVersions, 0, _slotInterDijkstraVersions.Length);
            }

            if (goalManager.ActiveGoalCount == 0)
            {
                return;
            }

            // Ensure goal tiles are extracted and requested
            var activeGoals = goalManager.ActiveGoalsArray;
            for (var i = 0; i < activeGoals.Length; i++)
            {
                var gTile = WorldToTile(activeGoals[i].Position);
                RequestTileActive(gTile);
            }

            // Recompute inter-tile portal Dijkstra only when slot goals, portal EMA/topology, or requested tile set changed (zero steady-state GC)
            for (var slot = 0; slot < SlotCount; slot++)
            {
                if (slot == CrowdGoalSlotManager.AllGoalsSlot || goalManager.TryGetSlotGoal(slot, out _))
                {
                    var interVer = HashVersion(goalManager.GetSlotVersion(slot), _portalGraphVersion, 1u);
                    if (_newTileSeenThisFrame || _slotInterDijkstraVersions[slot] != interVer)
                    {
                        ComputeInterTilePortalFieldForSlot(slot, goalManager);
                        _slotInterDijkstraVersions[slot] = interVer;
                    }
                }
            }

            // Amortize density-only refreshes every 8 frames (and freeze them during active destruction frames)
            var densityRefreshTick = allowAmortizedDensityRefresh && ((_frameCounter & 7) == 0);

            // Allocate LRU slots and integrate up to tileRebuildBudget dirty tiles
            _rebuildCandidates.Clear();
            foreach (var tileCoord in _requestedTilesThisFrame)
            {
                if (!_staticTiles.TryGetValue(tileCoord, out var st) || st.Spans.Length == 0)
                {
                    continue;
                }

                var dyn = EnsureDynamicTile(tileCoord, st);
                var needsAny = false;
                for (var s = 0; s < SlotCount; s++)
                {
                    if (s > 0 && !goalManager.TryGetSlotGoal(s, out _))
                    {
                        continue;
                    }

                    var targetVer = HashVersion(goalManager.GetSlotVersion(s), _portalGraphVersion, st.Version);
                    if (
                        dyn.IntegratedSlotVersions[s] != targetVer
                        || (densityRefreshTick && dyn.HasNonZeroDensity != 0)
                    )
                    {
                        needsAny = true;
                        break;
                    }
                }

                if (needsAny)
                {
                    _rebuildCandidates.Add(tileCoord);
                }
            }

            if (_rebuildCandidates.Count == 0)
            {
                return;
            }

            // Sort candidates closest-to-goal first so goal tiles integrate before downstream neighbors
            var budget = math.min(_rebuildCandidates.Count, math.max(1, tileRebuildBudget));
            SortTilesByMinActiveSlotDistance(_rebuildCandidates, goalManager);

            for (var s = 0; s < SlotCount; s++)
            {
                if (s > 0 && !goalManager.TryGetSlotGoal(s, out _))
                {
                    continue;
                }

                SortPrefixBySlotDistance(_rebuildCandidates, budget, s);
                for (var i = 0; i < budget; i++)
                {
                    var tileCoord = _rebuildCandidates[i];
                    if (
                        !_staticTiles.TryGetValue(tileCoord, out var st)
                        || !_dynamicTiles.TryGetValue(tileCoord, out var dyn)
                    )
                    {
                        continue;
                    }

                    var targetVer = HashVersion(goalManager.GetSlotVersion(s), _portalGraphVersion, st.Version);
                    if (
                        dyn.IntegratedSlotVersions[s] == targetVer
                        && (!densityRefreshTick || dyn.HasNonZeroDensity == 0)
                    )
                    {
                        continue;
                    }

                    IntegrateTileSlot(st, dyn, s, goalManager);
                    dyn.IntegratedSlotVersions[s] = targetVer;
                }
            }
        }

        public bool TrySampleFlow(
            float3 worldPos,
            int goalSlot,
            CrowdGoalSlotManager goalManager,
            ref GroundAgentPortalHold portalHold,
            float deltaTime,
            out float3 flowDir,
            out float estimatedDistanceMeters,
            out float snappedGroundY
        )
        {
            flowDir = float3.zero;
            estimatedDistanceMeters = float.MaxValue;
            snappedGroundY = worldPos.y;

            var ro = _volume.AsReadOnly();
            var voxel = ro.WorldToVoxel(worldPos);
            var tileCoord = VoxelToTile(voxel);
            if (!_staticTiles.TryGetValue(tileCoord, out var st) || st.Spans.Length == 0)
            {
                return false;
            }

            var spanIdx = FindSpanInStaticTile(st, voxel);
            if (spanIdx < 0)
            {
                return false;
            }

            var span = st.Spans[spanIdx];
            snappedGroundY = _volume.Origin.y + span.Y * _volume.VoxelSize;

            var clampedSlot = math.clamp(goalSlot, 0, SlotCount - 1);
            if (!_dynamicTiles.TryGetValue(tileCoord, out var dyn))
            {
                return false;
            }

            _lruPool.TryGetAndTouch(tileCoord, out _);

            // Fast path: direct Bresenham LOS inside goal tile when uniform unobstructed floor exists
            if (
                TryDirectGoalBresenhamLos(
                    worldPos,
                    voxel,
                    span,
                    clampedSlot,
                    goalManager,
                    out var losDir,
                    out var losDist
                )
            )
            {
                flowDir = losDir;
                estimatedDistanceMeters = losDist;
                return true;
            }

            var slotBase = clampedSlot * st.Spans.Length;
            var cell = dyn.SlotCells[slotBase + spanIdx];
            if (cell.IntegrationCost >= BurstGroundTileIntegrateJob.UnreachableCost)
            {
                // Isolated tile or unreachable island: steer toward nearest walkable goal projection if in same tile
                return false;
            }

            // Same-layer bilinear gradient interpolation across 2x2 neighboring columns
            var localPos = (worldPos - _volume.Origin) * _volume.InvVoxelSize;
            var tileOriginX = tileCoord.x * _tileDim;
            var tileOriginZ = tileCoord.y * _tileDim;
            var fx = math.clamp(localPos.x - tileOriginX - 0.5f, 0f, _tileDim - 1.001f);
            var fz = math.clamp(localPos.z - tileOriginZ - 0.5f, 0f, _tileDim - 1.001f);
            var x0 = (int)math.floor(fx);
            var z0 = (int)math.floor(fz);
            var tx = fx - x0;
            var tz = fz - z0;

            var dirSum = float2.zero;
            var weightSum = 0f;
            SampleBilinearCorner(st, dyn, slotBase, x0, z0, span.Y, (1f - tx) * (1f - tz), ref dirSum, ref weightSum);
            SampleBilinearCorner(st, dyn, slotBase, x0 + 1, z0, span.Y, tx * (1f - tz), ref dirSum, ref weightSum);
            SampleBilinearCorner(st, dyn, slotBase, x0, z0 + 1, span.Y, (1f - tx) * tz, ref dirSum, ref weightSum);
            SampleBilinearCorner(st, dyn, slotBase, x0 + 1, z0 + 1, span.Y, tx * tz, ref dirSum, ref weightSum);

            var dir2 =
                weightSum > 1e-4f
                    ? math.normalizesafe(dirSum, new float2(cell.FlowX, cell.FlowZ))
                    : math.normalizesafe(new float2(cell.FlowX, cell.FlowZ), float2.zero);

            // Apply per-agent portal hold hysteresis (0.5s timer + 15% switching threshold)
            var islandKey = (tileCoord, span.LocalIslandId);
            if (_slotBestPortalToGoal[clampedSlot].TryGetValue(islandKey, out var bestPortalId) && bestPortalId >= 0)
            {
                portalHold.HoldTimer = math.max(0f, portalHold.HoldTimer - deltaTime);
                var bestCost = cell.IntegrationCost * 0.1f * _volume.VoxelSize;
                if (portalHold.HeldPortalId < 0 || portalHold.HeldPortalId >= _portals.Count)
                {
                    portalHold.HeldPortalId = bestPortalId;
                    portalHold.HoldTimer = AgentPortalHoldSeconds;
                    portalHold.HeldEstimatedCost = bestCost;
                }
                else if (portalHold.HeldPortalId != bestPortalId)
                {
                    var switchThreshold = portalHold.HeldEstimatedCost * (1f - AgentPortalSwitchHysteresisRatio);
                    if (portalHold.HoldTimer <= 0f || bestCost < switchThreshold)
                    {
                        portalHold.HeldPortalId = bestPortalId;
                        portalHold.HoldTimer = AgentPortalHoldSeconds;
                        portalHold.HeldEstimatedCost = bestCost;
                    }
                    else
                    {
                        // Maintain gentle blend toward held portal midpoint to prevent lane oscillation
                        var heldMid = _portals[portalHold.HeldPortalId].WorldMidpoint;
                        var toHeld = new float2(heldMid.x - worldPos.x, heldMid.z - worldPos.z);
                        if (math.lengthsq(toHeld) > 0.25f)
                        {
                            dir2 = math.normalizesafe(dir2 * 0.65f + math.normalize(toHeld) * 0.35f, dir2);
                        }
                    }
                }
            }

            flowDir = new float3(dir2.x, 0f, dir2.y);
            estimatedDistanceMeters = cell.IntegrationCost * 0.1f * _volume.VoxelSize;
            return math.lengthsq(flowDir) > 1e-4f;
        }

        public bool TrySnapToGround(float3 worldPos, out float snappedY)
        {
            var voxel = _volume.AsReadOnly().WorldToVoxel(worldPos);
            var tileCoord = VoxelToTile(voxel);
            if (!_staticTiles.TryGetValue(tileCoord, out var st))
            {
                ExtractStaticTile(tileCoord);
                _staticTiles.TryGetValue(tileCoord, out st);
            }

            if (st != null && st.Spans.Length > 0)
            {
                var idx = FindSpanInStaticTile(st, voxel);
                if (idx >= 0)
                {
                    snappedY = _volume.Origin.y + st.Spans[idx].Y * _volume.VoxelSize;
                    return true;
                }
            }

            snappedY = worldPos.y;
            return false;
        }

        public void CopySampleFlowVectorsForOverlay(
            int goalSlot,
            List<(float3 Position, float3 Direction, float Cost)> destination,
            int stride = 2
        )
        {
            var clampedSlot = math.clamp(goalSlot, 0, SlotCount - 1);
            var step = math.max(1, stride);
            foreach (var kvp in _dynamicTiles)
            {
                var tileCoord = kvp.Key;
                var dyn = kvp.Value;
                if (!_staticTiles.TryGetValue(tileCoord, out var st) || st.Spans.Length == 0)
                {
                    continue;
                }

                var slotBase = clampedSlot * st.Spans.Length;
                for (var i = 0; i < st.Spans.Length; i++)
                {
                    var sp = st.Spans[i];
                    var lx = sp.ColumnIndex % _tileDim;
                    var lz = sp.ColumnIndex / _tileDim;
                    if ((lx % step) != 0 || (lz % step) != 0)
                    {
                        continue;
                    }

                    var c = dyn.SlotCells[slotBase + i];
                    if (c.IntegrationCost >= BurstGroundTileIntegrateJob.UnreachableCost)
                    {
                        continue;
                    }

                    var dir = math.normalizesafe(new float3(c.FlowX, 0f, c.FlowZ), float3.zero);
                    if (math.lengthsq(dir) < 1e-4f)
                    {
                        continue;
                    }

                    var wx = _volume.Origin.x + (tileCoord.x * _tileDim + lx + 0.5f) * _volume.VoxelSize;
                    var wy = _volume.Origin.y + (sp.Y + 0.15f) * _volume.VoxelSize;
                    var wz = _volume.Origin.z + (tileCoord.y * _tileDim + lz + 0.5f) * _volume.VoxelSize;
                    destination.Add((new float3(wx, wy, wz), dir, c.IntegrationCost * 0.1f * _volume.VoxelSize));
                }
            }
        }

        private void ExtractStaticTile(int2 tileCoord)
        {
            var ro = _volume.AsReadOnly();
            var originX = tileCoord.x * _tileDim;
            var originZ = tileCoord.y * _tileDim;
            var minY = _volume.MinChunk.y * VoxelGridCoord.ChunkSize;
            var maxY = (_volume.MaxChunk.y + 1) * VoxelGridCoord.ChunkSize - 1;

            var spansList = new List<GroundSpanStatic>(_tileColumns * 2);
            var colStart = new NativeArray<int>(_tileColumns, Allocator.Persistent);
            var colCount = new NativeArray<byte>(_tileColumns, Allocator.Persistent);
            byte maxLayers = 0;
            var isClearTile = true;
            var firstYSet = false;
            short firstY = 0;

            for (var lz = 0; lz < _tileDim; lz++)
            {
                var wz = originZ + lz;
                for (var lx = 0; lx < _tileDim; lx++)
                {
                    var wx = originX + lx;
                    var colIdx = lz * _tileDim + lx;
                    colStart[colIdx] = spansList.Count;
                    byte layerCount = 0;

                    for (var wy = minY; wy <= maxY; wy++)
                    {
                        var v = new int3(wx, wy, wz);
                        var cell = ro.GetCell(v);
                        if ((cell.SurfaceMask & VoxelCell.SurfaceNegY) == 0 || !cell.IsEmpty)
                        {
                            continue;
                        }

                        if (!_profile.AllowsArea(cell.AreaId))
                        {
                            continue;
                        }

                        if (!TraversalRules.IsGroundPassable(in ro, v, in cell, in _profile))
                        {
                            continue;
                        }

                        var areaMult = _profile.GetAreaCostMultiplier(cell.AreaId);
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

                        spansList.Add(
                            new GroundSpanStatic
                            {
                                Y = (short)wy,
                                ColumnIndex = (ushort)colIdx,
                                LayerIndex = layerCount,
                                AreaId = cell.AreaId,
                                BaseCost = quantizedCost,
                                LocalIslandId = byte.MaxValue,
                                CardinalMask = 0,
                                Pad = 0,
                            }
                        );
                        layerCount++;
                        if (layerCount >= 8)
                        {
                            break;
                        }
                    }

                    colCount[colIdx] = layerCount;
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

            var spansArr = new NativeArray<GroundSpanStatic>(spansList.Count, Allocator.Persistent);
            for (var i = 0; i < spansList.Count; i++)
            {
                spansArr[i] = spansList[i];
            }

            // Label local connected components (islands) inside this tile via BFS
            byte islandCount = 0;
            if (spansArr.Length > 0)
            {
                var bfs = new Queue<int>(spansArr.Length);
                for (var i = 0; i < spansArr.Length; i++)
                {
                    if (spansArr[i].LocalIslandId != byte.MaxValue)
                    {
                        continue;
                    }

                    var curIsland = islandCount;
                    if (islandCount < 254)
                    {
                        islandCount++;
                    }

                    var sp = spansArr[i];
                    sp.LocalIslandId = curIsland;
                    spansArr[i] = sp;
                    bfs.Enqueue(i);

                    while (bfs.Count > 0)
                    {
                        var u = bfs.Dequeue();
                        var uSpan = spansArr[u];
                        var ux = uSpan.ColumnIndex % _tileDim;
                        var uz = uSpan.ColumnIndex / _tileDim;
                        for (var d = 0; d < 4; d++)
                        {
                            var nx = ux + (d == 0 ? 1 : (d == 1 ? -1 : 0));
                            var nz = uz + (d == 2 ? 1 : (d == 3 ? -1 : 0));
                            if ((uint)nx >= (uint)_tileDim || (uint)nz >= (uint)_tileDim)
                            {
                                continue;
                            }

                            var nb = FindCompatibleSpanInArrays(spansArr, colStart, colCount, nx, nz, uSpan.Y);
                            if (nb >= 0 && spansArr[nb].LocalIslandId == byte.MaxValue)
                            {
                                var nbSp = spansArr[nb];
                                nbSp.LocalIslandId = curIsland;
                                spansArr[nb] = nbSp;
                                bfs.Enqueue(nb);
                            }
                        }
                    }
                }
            }

            uint nextVersion = 1u;
            if (_staticTiles.TryGetValue(tileCoord, out var oldTile))
            {
                _totalStaticBytes -= oldTile.StaticBytes;
                nextVersion = oldTile.Version + 1u;
                oldTile.Dispose();
            }

            var entry = new StaticTileEntry
            {
                TileCoord = tileCoord,
                Spans = spansArr,
                ColumnStart = colStart,
                ColumnCount = colCount,
                MaxLayers = maxLayers,
                IsClearTile = (byte)(isClearTile ? 1 : 0),
                LocalIslandCount = islandCount,
                Version = nextVersion,
            };
            _staticTiles[tileCoord] = entry;
            _totalStaticBytes += entry.StaticBytes;
            _dynamicTiles.TryGetValue(tileCoord, out var curDyn);
            UpdateBurstTileView(tileCoord, entry, curDyn);
            _portalsDirty = true;
        }

        private void ExtractStaticTilesBatchBurst(NativeArray<int2> targetTiles)
        {
            var count = targetTiles.Length;
            if (count == 0)
            {
                return;
            }

            const int maxSpans = BurstExtractGroundTilesBatchJob.MaxSpansPerTile;
            var neededSpans = count * maxSpans;
            var neededCols = count * _tileColumns;
            if (_extractSpansScratch.Length < neededSpans)
            {
                _extractSpansScratch.ResizeUninitialized(neededSpans);
            }

            if (_extractColStartScratch.Length < neededCols)
            {
                _extractColStartScratch.ResizeUninitialized(neededCols);
            }

            if (_extractColCountScratch.Length < neededCols)
            {
                _extractColCountScratch.ResizeUninitialized(neededCols);
            }

            if (_extractBfsScratch.Length < neededSpans)
            {
                _extractBfsScratch.ResizeUninitialized(neededSpans);
            }

            if (_extractResultsScratch.Length < count)
            {
                _extractResultsScratch.ResizeUninitialized(count);
            }

            var job = new BurstExtractGroundTilesBatchJob
            {
                Volume = _volume.AsReadOnly(),
                TargetTiles = targetTiles,
                Profile = _profile,
                TileDim = _tileDim,
                MinY = _volume.MinChunk.y * VoxelGridCoord.ChunkSize,
                MaxY = (_volume.MaxChunk.y + 1) * VoxelGridCoord.ChunkSize - 1,
                MaxStepVoxels = _maxStepVoxels,
                MaxDropVoxels = _maxDropVoxels,
                OutSpans = _extractSpansScratch.AsArray().GetSubArray(0, neededSpans),
                OutColumnStart = _extractColStartScratch.AsArray().GetSubArray(0, neededCols),
                OutColumnCount = _extractColCountScratch.AsArray().GetSubArray(0, neededCols),
                BfsScratchQueue = _extractBfsScratch.AsArray().GetSubArray(0, neededSpans),
                OutResults = _extractResultsScratch.AsArray().GetSubArray(0, count),
            };
            job.Schedule(count, 1).Complete();

            for (var i = 0; i < count; i++)
            {
                var tileCoord = targetTiles[i];
                var res = _extractResultsScratch[i];
                var spansArr = new NativeArray<GroundSpanStatic>(res.SpanCount, Allocator.Persistent);
                if (res.SpanCount > 0)
                {
                    NativeArray<GroundSpanStatic>.Copy(
                        _extractSpansScratch.AsArray(),
                        i * maxSpans,
                        spansArr,
                        0,
                        res.SpanCount
                    );
                }

                var colStart = new NativeArray<int>(_tileColumns, Allocator.Persistent);
                var colCount = new NativeArray<byte>(_tileColumns, Allocator.Persistent);
                NativeArray<int>.Copy(_extractColStartScratch.AsArray(), i * _tileColumns, colStart, 0, _tileColumns);
                NativeArray<byte>.Copy(_extractColCountScratch.AsArray(), i * _tileColumns, colCount, 0, _tileColumns);

                uint nextVersion = 1u;
                if (_staticTiles.TryGetValue(tileCoord, out var oldTile))
                {
                    _totalStaticBytes -= oldTile.StaticBytes;
                    nextVersion = oldTile.Version + 1u;
                    oldTile.Dispose();
                }

                var entry = new StaticTileEntry
                {
                    TileCoord = tileCoord,
                    Spans = spansArr,
                    ColumnStart = colStart,
                    ColumnCount = colCount,
                    MaxLayers = res.MaxLayers,
                    IsClearTile = res.IsClearTile,
                    LocalIslandCount = res.LocalIslandCount,
                    Version = nextVersion,
                };
                _staticTiles[tileCoord] = entry;
                _totalStaticBytes += entry.StaticBytes;
                _dynamicTiles.TryGetValue(tileCoord, out var curDyn);
                UpdateBurstTileView(tileCoord, entry, curDyn);
            }

            _portalsDirty = true;
        }

        private unsafe void UpdateBurstTileView(int2 tileCoord, StaticTileEntry st, DynamicTileEntry? dyn)
        {
            if (_burstTileViews.Count() + 1 >= (int)(_burstTileViews.Capacity * 0.75f))
            {
                _burstTileViews.Capacity = math.max(64, _burstTileViews.Capacity * 2);
            }

            var view = new GroundTileBurstView
            {
                Spans = st.Spans.Length > 0 ? (GroundSpanStatic*)st.Spans.GetUnsafeReadOnlyPtr() : null,
                ColumnStart = (int*)st.ColumnStart.GetUnsafeReadOnlyPtr(),
                ColumnCount = (byte*)st.ColumnCount.GetUnsafeReadOnlyPtr(),
                SlotCells =
                    dyn != null && dyn.SlotCells.Length > 0
                        ? (GroundFlowSlotCell*)dyn.SlotCells.GetUnsafeReadOnlyPtr()
                        : null,
                Density = dyn != null && dyn.Density.Length > 0 ? (byte*)dyn.Density.GetUnsafePtr() : null,
                SpanCount = st.Spans.Length,
                TileDim = (byte)_tileDim,
                HasDynamic = (byte)(dyn != null ? 1 : 0),
            };
            _burstTileViews[tileCoord] = view;
        }

        private void RebuildPortalGraph()
        {
            _portals.Clear();
            _islandToPortals.Clear();
            _globalIslandIds.Clear();

            // Connect +X and +Z borders between adjacent static tiles to form multi-layer N-way portals
            foreach (var kvp in _staticTiles)
            {
                var tileA = kvp.Key;
                var stA = kvp.Value;
                if (stA.Spans.Length == 0)
                {
                    continue;
                }

                var tilePosX = tileA + new int2(1, 0);
                if (_staticTiles.TryGetValue(tilePosX, out var stPosX) && stPosX.Spans.Length > 0)
                {
                    ExtractBorderPortals(tileA, stA, tilePosX, stPosX, alongZ: true);
                }

                var tilePosZ = tileA + new int2(0, 1);
                if (_staticTiles.TryGetValue(tilePosZ, out var stPosZ) && stPosZ.Spans.Length > 0)
                {
                    ExtractBorderPortals(tileA, stA, tilePosZ, stPosZ, alongZ: false);
                }
            }

            // Compute Global Island IDs via BFS over local islands linked by portals
            var nextGlobalId = 1;
            var queue = new Queue<(int2 Tile, byte LocalIsland)>(128);
            foreach (var kvp in _staticTiles)
            {
                var t = kvp.Key;
                var cnt = kvp.Value.LocalIslandCount;
                for (byte li = 0; li < cnt; li++)
                {
                    var key = (t, li);
                    if (_globalIslandIds.ContainsKey(key))
                    {
                        continue;
                    }

                    var gid = nextGlobalId++;
                    _globalIslandIds[key] = gid;
                    queue.Enqueue(key);
                    while (queue.Count > 0)
                    {
                        var cur = queue.Dequeue();
                        if (!_islandToPortals.TryGetValue(cur, out var pList))
                        {
                            continue;
                        }

                        for (var i = 0; i < pList.Count; i++)
                        {
                            var pid = pList[i];
                            var p = _portals[pid];
                            p.GlobalIslandId = gid;
                            _portals[pid] = p;
                            var other =
                                math.all(p.TileA == cur.Tile) && p.LocalIslandA == cur.LocalIsland
                                    ? (p.TileB, p.LocalIslandB)
                                    : (p.TileA, p.LocalIslandA);
                            if (!_globalIslandIds.ContainsKey(other))
                            {
                                _globalIslandIds[other] = gid;
                                queue.Enqueue(other);
                            }
                        }
                    }
                }
            }

            _portalsDirty = false;
            _portalGraphVersion++;
        }

        private void ExtractBorderPortals(int2 tileA, StaticTileEntry stA, int2 tileB, StaticTileEntry stB, bool alongZ)
        {
            var pairAccumulator =
                new Dictionary<(byte IslandA, byte IslandB), (int Count, int MidSpanA, int MidSpanB, float3 SumPos)>();
            for (var i = 0; i < _tileDim; i++)
            {
                var ax = alongZ ? _tileDim - 1 : i;
                var az = alongZ ? i : _tileDim - 1;
                var bx = alongZ ? 0 : i;
                var bz = alongZ ? i : 0;

                var colA = az * _tileDim + ax;
                var startA = stA.ColumnStart[colA];
                var countA = stA.ColumnCount[colA];
                for (var ka = 0; ka < countA; ka++)
                {
                    var idxA = startA + ka;
                    var spA = stA.Spans[idxA];
                    var idxB = FindCompatibleSpanInArrays(stB.Spans, stB.ColumnStart, stB.ColumnCount, bx, bz, spA.Y);
                    if (idxB < 0)
                    {
                        continue;
                    }

                    var spB = stB.Spans[idxB];
                    var pair = (spA.LocalIslandId, spB.LocalIslandId);
                    var worldPos = new float3(
                        _volume.Origin.x + (tileA.x * _tileDim + ax + (alongZ ? 1.0f : 0.5f)) * _volume.VoxelSize,
                        _volume.Origin.y + ((spA.Y + spB.Y) * 0.5f) * _volume.VoxelSize,
                        _volume.Origin.z + (tileA.y * _tileDim + az + (alongZ ? 0.5f : 1.0f)) * _volume.VoxelSize
                    );
                    if (!pairAccumulator.TryGetValue(pair, out var acc))
                    {
                        pairAccumulator[pair] = (1, idxA, idxB, worldPos);
                    }
                    else
                    {
                        var nextCount = acc.Count + 1;
                        // Keep the span near the middle of the opening as representative portal anchor
                        var midA = (nextCount & 1) == 0 ? idxA : acc.MidSpanA;
                        var midB = (nextCount & 1) == 0 ? idxB : acc.MidSpanB;
                        pairAccumulator[pair] = (nextCount, midA, midB, acc.SumPos + worldPos);
                    }
                }
            }

            foreach (var kvp in pairAccumulator)
            {
                var pid = _portals.Count;
                var acc = kvp.Value;
                var portal = new GroundPortal
                {
                    PortalId = pid,
                    TileA = tileA,
                    TileB = tileB,
                    LocalIslandA = kvp.Key.IslandA,
                    LocalIslandB = kvp.Key.IslandB,
                    SpanIndexA = (short)acc.MidSpanA,
                    SpanIndexB = (short)acc.MidSpanB,
                    WidthMeters = acc.Count * _volume.VoxelSize,
                    CongestionEma = 0f,
                    CostMultiplier = 1f,
                    GlobalIslandId = 0,
                    WorldMidpoint = acc.SumPos / acc.Count,
                    AgentCountThisFrame = 0,
                };
                _portals.Add(portal);

                AddIslandPortalLink((tileA, kvp.Key.IslandA), pid);
                AddIslandPortalLink((tileB, kvp.Key.IslandB), pid);
            }
        }

        private void AddIslandPortalLink((int2 Tile, byte LocalIsland) key, int portalId)
        {
            if (!_islandToPortals.TryGetValue(key, out var list))
            {
                list = new List<int>(4);
                _islandToPortals[key] = list;
            }

            list.Add(portalId);
        }

        private void ComputeInterTilePortalFieldForSlot(int slot, CrowdGoalSlotManager goalManager)
        {
            var distMap = _slotIslandDistances[slot];
            var bestPortalMap = _slotBestPortalToGoal[slot];
            distMap.Clear();
            bestPortalMap.Clear();

            var goalPositions = new List<float3>(16);
            var reachedGlobalIslands = new HashSet<int>();
            var pq = new List<((int2 Tile, byte Island) Key, ushort Dist)>(128);

            if (slot == CrowdGoalSlotManager.AllGoalsSlot)
            {
                var goals = goalManager.ActiveGoalsArray;
                for (var i = 0; i < goals.Length; i++)
                {
                    SeedGoalIsland(goals[i].Position, distMap, bestPortalMap, reachedGlobalIslands, pq, goalPositions);
                }
            }
            else if (goalManager.TryGetSlotGoal(slot, out var singleGoal))
            {
                SeedGoalIsland(singleGoal.Position, distMap, bestPortalMap, reachedGlobalIslands, pq, goalPositions);
            }

            // Island Surrogate Resolution (3-stage expanding scan 16m -> 48m -> all):
            // For any active requested tile whose GlobalIslandId has no goal, inject closest reachable surrogate into the SAME slot.
            if (goalPositions.Count > 0)
            {
                var resolvedSurrogateIslands = new HashSet<int>(reachedGlobalIslands);
                foreach (var reqTile in _requestedTilesThisFrame)
                {
                    if (!_staticTiles.TryGetValue(reqTile, out var st) || st.LocalIslandCount == 0)
                    {
                        continue;
                    }

                    for (byte li = 0; li < st.LocalIslandCount; li++)
                    {
                        var key = (reqTile, li);
                        if (!_globalIslandIds.TryGetValue(key, out var gid) || !resolvedSurrogateIslands.Add(gid))
                        {
                            continue;
                        }

                        var surrogate = FindSurrogateTileInIsland(gid, reqTile, goalPositions);
                        if (surrogate.HasValue)
                        {
                            distMap[surrogate.Value] = 0;
                            bestPortalMap[surrogate.Value] = -1;
                            PushPortalHeap(pq, (surrogate.Value, 0));
                        }
                    }
                }
            }

            // Inter-tile Dijkstra weighted by tile span width and clamped portal congestion EMA
            var baseTileStepCost = _tileDim * BurstGroundTileIntegrateJob.CardinalCostBase;
            while (pq.Count > 0)
            {
                var (cur, curDist) = PopPortalHeap(pq);
                if (distMap.TryGetValue(cur, out var known) && curDist > known)
                {
                    continue;
                }

                if (!_islandToPortals.TryGetValue(cur, out var pList))
                {
                    continue;
                }

                for (var i = 0; i < pList.Count; i++)
                {
                    var pid = pList[i];
                    var p = _portals[pid];
                    var other =
                        math.all(p.TileA == cur.Item1) && p.LocalIslandA == cur.Item2
                            ? (p.TileB, p.LocalIslandB)
                            : (p.TileA, p.LocalIslandA);
                    var step = (int)math.round(baseTileStepCost * p.CostMultiplier);
                    var cand = curDist + math.max(10, step);
                    if (cand >= BurstGroundTileIntegrateJob.UnreachableCost)
                    {
                        continue;
                    }

                    if (!distMap.TryGetValue(other, out var oldDist) || cand < oldDist)
                    {
                        distMap[other] = (ushort)cand;
                        bestPortalMap[other] = pid;
                        PushPortalHeap(pq, (other, (ushort)cand));
                    }
                }
            }
        }

        private void SeedGoalIsland(
            float3 goalWorld,
            Dictionary<(int2, byte), ushort> distMap,
            Dictionary<(int2, byte), int> bestPortalMap,
            HashSet<int> reachedGlobalIslands,
            List<((int2, byte), ushort)> pq,
            List<float3> goalPositions
        )
        {
            goalPositions.Add(goalWorld);
            var voxel = _volume.AsReadOnly().WorldToVoxel(goalWorld);
            var tile = VoxelToTile(voxel);
            if (!_staticTiles.TryGetValue(tile, out var st) || st.Spans.Length == 0)
            {
                return;
            }

            var spanIdx = FindSpanInStaticTile(st, voxel);
            if (spanIdx < 0)
            {
                return;
            }

            var key = (tile, st.Spans[spanIdx].LocalIslandId);
            distMap[key] = 0;
            bestPortalMap[key] = -1;
            PushPortalHeap(pq, (key, 0));
            if (_globalIslandIds.TryGetValue(key, out var gid))
            {
                reachedGlobalIslands.Add(gid);
            }
        }

        private (int2 Tile, byte Island)? FindSurrogateTileInIsland(
            int targetGlobalIslandId,
            int2 originTile,
            List<float3> goalPositions
        )
        {
            var originWorld = TileCenterWorld(originTile);
            var radii = new[] { SurrogateStage1RadiusMeters, SurrogateStage2RadiusMeters, float.MaxValue };
            for (var stage = 0; stage < radii.Length; stage++)
            {
                var rSq = radii[stage] >= float.MaxValue ? float.MaxValue : radii[stage] * radii[stage];
                (int2 Tile, byte Island)? best = null;
                var bestGoalDistSq = float.MaxValue;
                foreach (var kvp in _globalIslandIds)
                {
                    if (kvp.Value != targetGlobalIslandId)
                    {
                        continue;
                    }

                    var center = TileCenterWorld(kvp.Key.Tile);
                    if (rSq < float.MaxValue && math.distancesq(center, originWorld) > rSq)
                    {
                        continue;
                    }

                    for (var g = 0; g < goalPositions.Count; g++)
                    {
                        var dSq = math.distancesq(center, goalPositions[g]);
                        if (dSq < bestGoalDistSq)
                        {
                            bestGoalDistSq = dSq;
                            best = kvp.Key;
                        }
                    }
                }

                if (best.HasValue)
                {
                    return best;
                }
            }

            return null;
        }

        private DynamicTileEntry EnsureDynamicTile(int2 tileCoord, StaticTileEntry st)
        {
            if (_dynamicTiles.TryGetValue(tileCoord, out var existing))
            {
                _lruPool.TryGetAndTouch(tileCoord, out _);
                return existing;
            }

            var spanCount = st.Spans.Length;
            var dyn = new DynamicTileEntry
            {
                TileCoord = tileCoord,
                SpanCount = spanCount,
                SlotCells = new NativeArray<GroundFlowSlotCell>(spanCount * SlotCount, Allocator.Persistent),
                Density = new NativeArray<byte>(spanCount, Allocator.Persistent),
            };

            _evictedScratch.Clear();
            _lruPool.TouchOrInsert(tileCoord, payloadIndex: 0, dyn.DynamicBytes, _evictedScratch);
            for (var i = 0; i < _evictedScratch.Count; i++)
            {
                var evKey = _evictedScratch[i].Key;
                if (_dynamicTiles.TryGetValue(evKey, out var evicted))
                {
                    evicted.Dispose();
                    _dynamicTiles.Remove(evKey);
                    if (_staticTiles.TryGetValue(evKey, out var evSt))
                    {
                        UpdateBurstTileView(evKey, evSt, null);
                    }
                }
            }

            _dynamicTiles[tileCoord] = dyn;
            UpdateBurstTileView(tileCoord, st, dyn);
            return dyn;
        }

        private void IntegrateTileSlot(
            StaticTileEntry st,
            DynamicTileEntry dyn,
            int slot,
            CrowdGoalSlotManager goalManager
        )
        {
            _seedScratch.Clear();

            // 1. Direct goal seeds inside this tile
            if (slot == CrowdGoalSlotManager.AllGoalsSlot)
            {
                var goals = goalManager.ActiveGoalsArray;
                for (var i = 0; i < goals.Length; i++)
                {
                    TryAddGoalSeedToTile(st, goals[i].Position);
                }
            }
            else if (goalManager.TryGetSlotGoal(slot, out var g))
            {
                TryAddGoalSeedToTile(st, g.Position);
            }

            // 2. Per-span exact border seeding from neighboring tiles plus consistent portal EMA congestion penalty
            var distMap = _slotIslandDistances[slot];
            var baseTileStepCost = _tileDim * BurstGroundTileIntegrateJob.CardinalCostBase;
            var seededAnyFromNeighbor = SeedBorderSpansFromNeighborTile(
                st,
                dyn,
                slot,
                new int2(1, 0),
                distMap,
                baseTileStepCost
            );
            seededAnyFromNeighbor |= SeedBorderSpansFromNeighborTile(
                st,
                dyn,
                slot,
                new int2(-1, 0),
                distMap,
                baseTileStepCost
            );
            seededAnyFromNeighbor |= SeedBorderSpansFromNeighborTile(
                st,
                dyn,
                slot,
                new int2(0, 1),
                distMap,
                baseTileStepCost
            );
            seededAnyFromNeighbor |= SeedBorderSpansFromNeighborTile(
                st,
                dyn,
                slot,
                new int2(0, -1),
                distMap,
                baseTileStepCost
            );

            for (byte li = 0; li < st.LocalIslandCount; li++)
            {
                var islandKey = (st.TileCoord, li);
                if (!distMap.TryGetValue(islandKey, out var myDist))
                {
                    continue;
                }

                // Coarse fallback if neighbor tile is not loaded in LRU yet
                if (!seededAnyFromNeighbor && _islandToPortals.TryGetValue(islandKey, out var pList))
                {
                    for (var i = 0; i < pList.Count; i++)
                    {
                        var p = _portals[pList[i]];
                        var isA = math.all(p.TileA == st.TileCoord) && p.LocalIslandA == li;
                        var otherKey = isA ? (p.TileB, p.LocalIslandB) : (p.TileA, p.LocalIslandA);
                        var localSpan = isA ? p.SpanIndexA : p.SpanIndexB;
                        if (distMap.TryGetValue(otherKey, out var nbDist) && nbDist < myDist)
                        {
                            var congestionPenalty = (int)
                                math.round(baseTileStepCost * math.max(0f, p.CostMultiplier - 1f));
                            var seedCost = (ushort)
                                math.min(
                                    BurstGroundTileIntegrateJob.UnreachableCost - 1,
                                    nbDist + BurstGroundTileIntegrateJob.CardinalCostBase + congestionPenalty
                                );
                            var otherTile = isA ? p.TileB : p.TileA;
                            var deltaTile = otherTile - st.TileCoord;
                            _seedScratch.Add(
                                new GroundTileSeed
                                {
                                    LocalSpanIndex = localSpan,
                                    InitialCost = seedCost,
                                    OutwardDirX = (sbyte)math.clamp(deltaTile.x, -1, 1),
                                    OutwardDirZ = (sbyte)math.clamp(deltaTile.y, -1, 1),
                                }
                            );
                        }
                    }
                }

                // Surrogate fallback seed when this tile was chosen as the closest reachable surrogate in a disconnected island
                if (myDist == 0 && _seedScratch.Length == 0 && st.Spans.Length > 0)
                {
                    var bestSpan = FindSpanClosestToAnyGoal(st, li, slot, goalManager);
                    if (bestSpan >= 0)
                    {
                        _seedScratch.Add(new GroundTileSeed { LocalSpanIndex = bestSpan, InitialCost = 0 });
                    }
                }
            }

            var spanCount = st.Spans.Length;
            var slotSlice = dyn.SlotCells.GetSubArray(slot * spanCount, spanCount);

            // Pass single slot slice to avoid NativeArray container aliasing across Dial sub-views
            var scratchSlot = _scratchPool.GetSlotSlice<byte>(0, 0, CrowdScratchPool.BytesPerSlot);

            var job = new BurstGroundTileIntegrateJob
            {
                TileDim = _tileDim,
                MaxStepVoxels = _maxStepVoxels,
                MaxDropVoxels = _maxDropVoxels,
                SpanCount = spanCount,
                IsClearTile = (byte)(st.IsClearTile != 0 && dyn.HasNonZeroDensity == 0 ? 1 : 0),
                Spans = st.Spans,
                ColumnStart = st.ColumnStart,
                ColumnCount = st.ColumnCount,
                Density = dyn.Density,
                Seeds = _seedScratch.AsArray(),
                SlotCells = slotSlice,
                ScratchSlot = scratchSlot,
            };
            job.Run();
        }

        private bool SeedBorderSpansFromNeighborTile(
            StaticTileEntry st,
            DynamicTileEntry dyn,
            int slot,
            int2 offset,
            Dictionary<(int2, byte), ushort> distMap,
            int baseTileStepCost
        )
        {
            var nbTile = st.TileCoord + offset;
            if (
                !_staticTiles.TryGetValue(nbTile, out var nbSt)
                || nbSt.Spans.Length == 0
                || !_dynamicTiles.TryGetValue(nbTile, out var nbDyn)
            )
            {
                return false;
            }

            var nbSlotBase = slot * nbSt.Spans.Length;
            var seeded = false;
            for (var k = 0; k < _tileDim; k++)
            {
                int lx;
                int lz;
                int nbLx;
                int nbLz;
                if (offset.x > 0)
                {
                    lx = _tileDim - 1;
                    lz = k;
                    nbLx = 0;
                    nbLz = k;
                }
                else if (offset.x < 0)
                {
                    lx = 0;
                    lz = k;
                    nbLx = _tileDim - 1;
                    nbLz = k;
                }
                else if (offset.y > 0)
                {
                    lx = k;
                    lz = _tileDim - 1;
                    nbLx = k;
                    nbLz = 0;
                }
                else
                {
                    lx = k;
                    lz = 0;
                    nbLx = k;
                    nbLz = _tileDim - 1;
                }

                var col = lz * _tileDim + lx;
                var start = st.ColumnStart[col];
                var count = st.ColumnCount[col];
                for (var s = 0; s < count; s++)
                {
                    var localSpanIdx = start + s;
                    var sp = st.Spans[localSpanIdx];
                    if (sp.BaseCost >= 255)
                    {
                        continue;
                    }

                    var nbSpanIdx = FindCompatibleSpanInArrays(
                        nbSt.Spans,
                        nbSt.ColumnStart,
                        nbSt.ColumnCount,
                        nbLx,
                        nbLz,
                        sp.Y
                    );
                    if (nbSpanIdx < 0)
                    {
                        continue;
                    }

                    var nbSp = nbSt.Spans[nbSpanIdx];
                    if (
                        !distMap.TryGetValue((st.TileCoord, sp.LocalIslandId), out var myDist)
                        || !distMap.TryGetValue((nbTile, nbSp.LocalIslandId), out var nbDist)
                        || nbDist >= myDist
                    )
                    {
                        continue;
                    }

                    var exactNbCost = nbDyn.SlotCells[nbSlotBase + nbSpanIdx].IntegrationCost;
                    if (exactNbCost >= BurstGroundTileIntegrateJob.UnreachableCost)
                    {
                        continue;
                    }

                    var portalMult = LookupPortalCostMultiplier(
                        st.TileCoord,
                        sp.LocalIslandId,
                        nbTile,
                        nbSp.LocalIslandId
                    );
                    var congestionPenalty = (int)math.round(baseTileStepCost * math.max(0f, portalMult - 1f));
                    var stepToHere =
                        math.max(1, (BurstGroundTileIntegrateJob.CardinalCostBase * sp.BaseCost + 5) / 10)
                        + dyn.Density[localSpanIdx] * BurstGroundTileIntegrateJob.DensityPenaltyScale;
                    var cand = math.min(
                        BurstGroundTileIntegrateJob.UnreachableCost - 1,
                        (int)exactNbCost + stepToHere + congestionPenalty
                    );
                    _seedScratch.Add(
                        new GroundTileSeed
                        {
                            LocalSpanIndex = localSpanIdx,
                            InitialCost = (ushort)cand,
                            OutwardDirX = (sbyte)math.clamp(offset.x, -1, 1),
                            OutwardDirZ = (sbyte)math.clamp(offset.y, -1, 1),
                        }
                    );
                    seeded = true;
                }
            }

            return seeded;
        }

        private float LookupPortalCostMultiplier(int2 tileA, byte islandA, int2 tileB, byte islandB)
        {
            if (!_islandToPortals.TryGetValue((tileA, islandA), out var pList))
            {
                return 1f;
            }

            for (var i = 0; i < pList.Count; i++)
            {
                var p = _portals[pList[i]];
                if (
                    (
                        math.all(p.TileA == tileA)
                        && p.LocalIslandA == islandA
                        && math.all(p.TileB == tileB)
                        && p.LocalIslandB == islandB
                    )
                    || (
                        math.all(p.TileB == tileA)
                        && p.LocalIslandB == islandA
                        && math.all(p.TileA == tileB)
                        && p.LocalIslandA == islandB
                    )
                )
                {
                    return p.CostMultiplier;
                }
            }

            return 1f;
        }

        private void SortTilesByMinActiveSlotDistance(List<int2> tiles, CrowdGoalSlotManager goalManager)
        {
            for (var i = 1; i < tiles.Count; i++)
            {
                var key = tiles[i];
                var keyDist = GetMinTileActiveDistance(key, goalManager);
                var j = i - 1;
                while (j >= 0 && GetMinTileActiveDistance(tiles[j], goalManager) > keyDist)
                {
                    tiles[j + 1] = tiles[j];
                    j--;
                }

                tiles[j + 1] = key;
            }
        }

        private void SortPrefixBySlotDistance(List<int2> tiles, int count, int slot)
        {
            for (var i = 1; i < count; i++)
            {
                var key = tiles[i];
                var keyDist = GetMinTileSlotDistance(key, slot);
                var j = i - 1;
                while (j >= 0 && GetMinTileSlotDistance(tiles[j], slot) > keyDist)
                {
                    tiles[j + 1] = tiles[j];
                    j--;
                }

                tiles[j + 1] = key;
            }
        }

        private ushort GetMinTileActiveDistance(int2 tileCoord, CrowdGoalSlotManager goalManager)
        {
            var best = BurstGroundTileIntegrateJob.UnreachableCost;
            for (var s = 0; s < SlotCount; s++)
            {
                if (s > 0 && !goalManager.TryGetSlotGoal(s, out _))
                {
                    continue;
                }

                var d = GetMinTileSlotDistance(tileCoord, s);
                if (d < best)
                {
                    best = d;
                }
            }

            return best;
        }

        private ushort GetMinTileSlotDistance(int2 tileCoord, int slot)
        {
            if (!_staticTiles.TryGetValue(tileCoord, out var st))
            {
                return BurstGroundTileIntegrateJob.UnreachableCost;
            }

            var distMap = _slotIslandDistances[slot];
            var best = BurstGroundTileIntegrateJob.UnreachableCost;
            for (byte li = 0; li < st.LocalIslandCount; li++)
            {
                if (distMap.TryGetValue((tileCoord, li), out var d) && d < best)
                {
                    best = d;
                }
            }

            return best;
        }

        private void TryAddGoalSeedToTile(StaticTileEntry st, float3 goalWorld)
        {
            var voxel = _volume.AsReadOnly().WorldToVoxel(goalWorld);
            if (!math.all(VoxelToTile(voxel) == st.TileCoord))
            {
                return;
            }

            var spanIdx = FindSpanInStaticTile(st, voxel);
            if (spanIdx >= 0)
            {
                _seedScratch.Add(new GroundTileSeed { LocalSpanIndex = spanIdx, InitialCost = 0 });
            }
        }

        private int FindSpanClosestToAnyGoal(
            StaticTileEntry st,
            byte localIsland,
            int slot,
            CrowdGoalSlotManager goalManager
        )
        {
            var goalPos = float3.zero;
            if (slot > 0 && goalManager.TryGetSlotGoal(slot, out var sg))
            {
                goalPos = sg.Position;
            }
            else if (goalManager.ActiveGoalCount > 0)
            {
                goalPos = goalManager.ActiveGoalsArray[0].Position;
            }
            else
            {
                return -1;
            }

            var bestIdx = -1;
            var bestDistSq = float.MaxValue;
            for (var i = 0; i < st.Spans.Length; i++)
            {
                var sp = st.Spans[i];
                if (sp.LocalIslandId != localIsland)
                {
                    continue;
                }

                var lx = sp.ColumnIndex % _tileDim;
                var lz = sp.ColumnIndex / _tileDim;
                var wp = new float3(
                    _volume.Origin.x + (st.TileCoord.x * _tileDim + lx + 0.5f) * _volume.VoxelSize,
                    _volume.Origin.y + sp.Y * _volume.VoxelSize,
                    _volume.Origin.z + (st.TileCoord.y * _tileDim + lz + 0.5f) * _volume.VoxelSize
                );
                var dSq = math.distancesq(wp, goalPos);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestIdx = i;
                }
            }

            return bestIdx;
        }

        private bool TryDirectGoalBresenhamLos(
            float3 worldPos,
            int3 startVoxel,
            in GroundSpanStatic startSpan,
            int slot,
            CrowdGoalSlotManager goalManager,
            out float3 dir,
            out float distMeters
        )
        {
            dir = float3.zero;
            distMeters = 0f;
            var goalPos = float3.zero;
            var foundGoal = false;
            if (slot > 0 && goalManager.TryGetSlotGoal(slot, out var sg))
            {
                goalPos = sg.Position;
                foundGoal = true;
            }
            else if (goalManager.TryGetNearestGoal(worldPos, out _, out var nearestPos, out _))
            {
                goalPos = nearestPos;
                foundGoal = true;
            }

            if (!foundGoal)
            {
                return false;
            }

            var ro = _volume.AsReadOnly();
            var goalVoxel = ro.WorldToVoxel(goalPos);
            var startTile = VoxelToTile(startVoxel);
            if (!math.all(startTile == VoxelToTile(goalVoxel)))
            {
                return false;
            }

            if (!_staticTiles.TryGetValue(startTile, out var st))
            {
                return false;
            }

            var sx = startVoxel.x - startTile.x * _tileDim;
            var sz = startVoxel.z - startTile.y * _tileDim;
            var gx = goalVoxel.x - startTile.x * _tileDim;
            var gz = goalVoxel.z - startTile.y * _tileDim;
            var steps = math.max(math.abs(gx - sx), math.abs(gz - sz));
            var curY = startSpan.Y;
            var refArea = startSpan.AreaId;

            if (steps > 0)
            {
                for (var i = 1; i <= steps; i++)
                {
                    var t = i / (float)steps;
                    var ix = (int)math.round(math.lerp(sx, gx, t));
                    var iz = (int)math.round(math.lerp(sz, gz, t));
                    var nb = FindCompatibleSpanInArrays(st.Spans, st.ColumnStart, st.ColumnCount, ix, iz, curY);
                    if (nb < 0 || st.Spans[nb].AreaId != refArea)
                    {
                        return false;
                    }

                    curY = st.Spans[nb].Y;
                }
            }

            var delta = new float3(goalPos.x - worldPos.x, 0f, goalPos.z - worldPos.z);
            distMeters = math.length(delta);
            dir = distMeters > 1e-4f ? delta / distMeters : float3.zero;
            return true;
        }

        private void SampleBilinearCorner(
            StaticTileEntry st,
            DynamicTileEntry dyn,
            int slotBase,
            int cx,
            int cz,
            short refY,
            float weight,
            ref float2 dirSum,
            ref float weightSum
        )
        {
            if (weight <= 1e-4f || (uint)cx >= (uint)_tileDim || (uint)cz >= (uint)_tileDim)
            {
                return;
            }

            var idx = FindCompatibleSpanInArrays(st.Spans, st.ColumnStart, st.ColumnCount, cx, cz, refY);
            if (idx < 0)
            {
                return;
            }

            var c = dyn.SlotCells[slotBase + idx];
            if (c.IntegrationCost >= BurstGroundTileIntegrateJob.UnreachableCost)
            {
                return;
            }

            var v = new float2(c.FlowX, c.FlowZ);
            var lenSq = math.lengthsq(v);
            if (lenSq <= 1e-4f)
            {
                return;
            }

            dirSum += (v * math.rsqrt(lenSq)) * weight;
            weightSum += weight;
        }

        private int FindSpanInStaticTile(StaticTileEntry st, int3 voxel)
        {
            var lx = math.clamp(voxel.x - st.TileCoord.x * _tileDim, 0, _tileDim - 1);
            var lz = math.clamp(voxel.z - st.TileCoord.y * _tileDim, 0, _tileDim - 1);
            var col = lz * _tileDim + lx;
            var start = st.ColumnStart[col];
            var count = st.ColumnCount[col];
            if (count > 0)
            {
                var bestIdx = -1;
                var bestAbsDy = int.MaxValue;
                for (var k = 0; k < count; k++)
                {
                    var idx = start + k;
                    var absDy = math.abs(st.Spans[idx].Y - voxel.y);
                    if (absDy < bestAbsDy)
                    {
                        bestAbsDy = absDy;
                        bestIdx = idx;
                    }
                }

                if (bestIdx >= 0 && bestAbsDy <= math.max(3, _maxDropVoxels + 1))
                {
                    return bestIdx;
                }
            }

            // Fallback: small 1-cell ring search when agent stands slightly off a step edge
            for (var dz = -1; dz <= 1; dz++)
            {
                var nz = lz + dz;
                if ((uint)nz >= (uint)_tileDim)
                {
                    continue;
                }

                for (var dx = -1; dx <= 1; dx++)
                {
                    var nx = lx + dx;
                    if ((uint)nx >= (uint)_tileDim)
                    {
                        continue;
                    }

                    var idx = FindCompatibleSpanInArrays(
                        st.Spans,
                        st.ColumnStart,
                        st.ColumnCount,
                        nx,
                        nz,
                        (short)voxel.y
                    );
                    if (idx >= 0)
                    {
                        return idx;
                    }
                }
            }

            return -1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int FindCompatibleSpanInArrays(
            NativeArray<GroundSpanStatic> spans,
            NativeArray<int> colStart,
            NativeArray<byte> colCount,
            int lx,
            int lz,
            short refY
        )
        {
            var col = lz * _tileDim + lx;
            var start = colStart[col];
            var count = colCount[col];
            var bestIdx = -1;
            var bestAbsDy = int.MaxValue;
            for (var k = 0; k < count; k++)
            {
                var idx = start + k;
                var dy = spans[idx].Y - refY;
                if (dy > _maxStepVoxels || dy < -_maxDropVoxels)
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

        private float3 TileCenterWorld(int2 tile) =>
            new(
                _volume.Origin.x + (tile.x * _tileDim + _tileDim * 0.5f) * _volume.VoxelSize,
                _volume.Origin.y,
                _volume.Origin.z + (tile.y * _tileDim + _tileDim * 0.5f) * _volume.VoxelSize
            );

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int FloorDiv(int a, int b)
        {
            var q = a / b;
            var r = a % b;
            return r < 0 ? q - 1 : q;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint HashVersion(uint a, uint b, uint c) => a * 73856093u ^ b * 19349663u ^ c * 83492791u;

        private static void PushPortalHeap(
            List<((int2, byte) Key, ushort Dist)> heap,
            ((int2, byte) Key, ushort Dist) item
        )
        {
            var idx = heap.Count;
            heap.Add(item);
            while (idx > 0)
            {
                var p = (idx - 1) >> 1;
                if (heap[p].Dist <= item.Dist)
                {
                    break;
                }

                heap[idx] = heap[p];
                idx = p;
            }

            heap[idx] = item;
        }

        private static ((int2, byte) Key, ushort Dist) PopPortalHeap(List<((int2, byte) Key, ushort Dist)> heap)
        {
            var root = heap[0];
            var lastIdx = heap.Count - 1;
            var last = heap[lastIdx];
            heap.RemoveAt(lastIdx);
            if (lastIdx > 0)
            {
                var idx = 0;
                var count = heap.Count;
                while (true)
                {
                    var left = (idx << 1) + 1;
                    if (left >= count)
                    {
                        break;
                    }

                    var right = left + 1;
                    var smallest = right < count && heap[right].Dist < heap[left].Dist ? right : left;
                    if (last.Dist <= heap[smallest].Dist)
                    {
                        break;
                    }

                    heap[idx] = heap[smallest];
                    idx = smallest;
                }

                heap[idx] = last;
            }

            return root;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var kvp in _staticTiles)
            {
                kvp.Value.Dispose();
            }

            _staticTiles.Clear();
            foreach (var kvp in _dynamicTiles)
            {
                kvp.Value.Dispose();
            }

            _dynamicTiles.Clear();
            _lruPool.Clear();
            if (_seedScratch.IsCreated)
            {
                _seedScratch.Dispose();
            }

            if (_burstTileViews.IsCreated)
            {
                _burstTileViews.Dispose();
            }

            if (_extractTargetsScratch.IsCreated)
            {
                _extractTargetsScratch.Dispose();
            }

            if (_extractSpansScratch.IsCreated)
            {
                _extractSpansScratch.Dispose();
            }

            if (_extractColStartScratch.IsCreated)
            {
                _extractColStartScratch.Dispose();
            }

            if (_extractColCountScratch.IsCreated)
            {
                _extractColCountScratch.Dispose();
            }

            if (_extractBfsScratch.IsCreated)
            {
                _extractBfsScratch.Dispose();
            }

            if (_extractResultsScratch.IsCreated)
            {
                _extractResultsScratch.Dispose();
            }
        }
    }
}
