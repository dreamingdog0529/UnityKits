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
                            // Prevent diagonal corner-cutting across missing cardinal spans along the agent's forward step (nb -> cur)
                            if (
                                FindReverseCompatibleSpan(cx + dx, cz, curSpan.Y) < 0
                                || FindReverseCompatibleSpan(cx, cz + dz, curSpan.Y) < 0
                            )
                            {
                                continue;
                            }
                        }

                        var nbIdx = FindReverseCompatibleSpan(nx, nz, curSpan.Y);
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
        private int FindReverseCompatibleSpan(int colX, int colZ, short targetY)
        {
            var col = colZ * TileDim + colX;
            var start = ColumnStart[col];
            var count = ColumnCount[col];
            var bestIdx = -1;
            var bestAbsDy = int.MaxValue;
            for (var k = 0; k < count; k++)
            {
                var idx = start + k;
                // Agent walks from Spans[idx] to targetY, so agentDy = targetY - Spans[idx].Y
                var agentDy = targetY - Spans[idx].Y;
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
        private static readonly float[] SurrogateStageRadiiSq =
        {
            SurrogateStage1RadiusMeters * SurrogateStage1RadiusMeters,
            SurrogateStage2RadiusMeters * SurrogateStage2RadiusMeters,
            float.MaxValue,
        };
        private const int SlotCount = CrowdGoalSlotManager.SlotCount;
        private const byte MinCongestedPostDecayDensity = 6;
        private const int MaxDensityOnlyTilesPerFrame = 1;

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
            public uint SurrogateCheckedPortalVersion;
            public byte SurrogateCheckedSlotMask;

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
            public byte MaxDensity;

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

        private readonly Dictionary<int2, StaticTileEntry> _staticTiles = new(512);
        private readonly Dictionary<int2, DynamicTileEntry> _dynamicTiles = new(512);
        private readonly Stack<StaticTileEntry> _freeStaticTileEntries = new(64);
        private readonly Stack<DynamicTileEntry> _freeDynamicTileEntries = new(512);
        private readonly CrowdLruPool<int2> _lruPool;
        private readonly List<(int2 Key, int PayloadIndex)> _evictedScratch = new(16);
        private readonly List<(int2 Coord, StaticTileEntry Static, DynamicTileEntry Dynamic)> _waveTargetsScratch = new(
            64
        );
        private NativeList<GroundPortal> _portals;
        private readonly Dictionary<(int2 Tile, byte LocalIsland), List<int>> _islandToPortals = new();
        private readonly uint[] _slotInterDijkstraVersions = new uint[SlotCount];
        private NativeParallelHashMap<int2, GroundTileBurstView> _burstTileViews;
        private NativeList<int2> _activeDensityTiles;
        private readonly HashSet<int2> _activeDensityTileSet = new(256);
        private NativeList<byte> _densityMaxScratch;
        private NativeArray<byte> _portalChangedScratch;
        private NativeList<GroundTileIntegrateTask> _batchTasksScratch;
        private NativeList<int2> _extractTargetsScratch;
        private NativeList<GroundSpanStatic> _extractSpansScratch;
        private NativeList<int> _extractColStartScratch;
        private NativeList<byte> _extractColCountScratch;
        private NativeList<int> _extractBfsScratch;
        private NativeList<GroundTileExtractionResult> _extractResultsScratch;
        private readonly List<float3> _dijkstraGoalsScratch = new(16);
        private readonly HashSet<int> _dijkstraReachedIslandsScratch = new(128);
        private readonly HashSet<int> _dijkstraSurrogateIslandsScratch = new(128);
        private readonly List<((int2 Tile, byte Island) Key, ushort Dist)> _dijkstraPqScratch = new(1024);
        private readonly List<int2> _densityCandidates = new(128);
        private readonly Dictionary<
            (byte IslandA, byte IslandB),
            (int Count, int MidSpanA, int MidSpanB, float3 SumPos, byte CanAtoB, byte CanBtoA)
        > _pairAccumulatorScratch = new(16);
        private readonly HashSet<int2> _dirtyTileSetScratch = new(128);
        private readonly HashSet<int> _removedPortalIdScratch = new(64);
        private readonly Stack<int> _freePortalSlots = new(64);
        private readonly Queue<(int2 Tile, byte LocalIsland)> _globalIslandQueueScratch = new(128);

        private struct IslandMask256
        {
            private ulong _m0;
            private ulong _m1;
            private ulong _m2;
            private ulong _m3;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Set(byte li)
            {
                if (li < 64)
                {
                    _m0 |= 1ul << li;
                }
                else if (li < 128)
                {
                    _m1 |= 1ul << (li - 64);
                }
                else if (li < 192)
                {
                    _m2 |= 1ul << (li - 128);
                }
                else
                {
                    _m3 |= 1ul << (li - 192);
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Has(byte li)
            {
                if (li < 64)
                {
                    return (_m0 & (1ul << li)) != 0ul;
                }

                if (li < 128)
                {
                    return (_m1 & (1ul << (li - 64))) != 0ul;
                }

                if (li < 192)
                {
                    return (_m2 & (1ul << (li - 128))) != 0ul;
                }

                return (_m3 & (1ul << (li - 192))) != 0ul;
            }
        }

        private int _frameCounter;
        private int _densityRefreshCursor;
        private int _dijkstraSlotCursor;
        private bool _newTileExtractedThisFrame;
        private byte _surrogateMissingSlotMaskThisFrame;
        private byte _slotHasGoalSeedMask;
        private bool _globalIslandsDirty;
        private readonly Dictionary<(int2 Tile, byte LocalIsland), int> _globalIslandIds = new(1024);
        private readonly Dictionary<int, List<(int2 Tile, byte LocalIsland)>> _globalIslandMembers = new(128);
        private readonly Dictionary<(int2 Tile, byte LocalIsland), ushort>[] _slotIslandDistances = new Dictionary<
            (int2 Tile, byte LocalIsland),
            ushort
        >[SlotCount];
        private readonly Dictionary<(int2 Tile, byte LocalIsland), int>[] _slotBestPortalToGoal = new Dictionary<
            (int2 Tile, byte LocalIsland),
            int
        >[SlotCount];
        private readonly Dictionary<int2, byte> _requestedTileSlotMasks = new(512);
        private readonly List<int2> _rebuildCandidates = new(256);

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

        internal bool IsDynamicTileActive(int2 tileCoord) => _dynamicTiles.ContainsKey(tileCoord);

        internal bool IsDynamicTilePinned(int2 tileCoord) => _lruPool.IsPinned(tileCoord);

        internal int PinnedDynamicTileCount => _lruPool.PinnedCount;

        internal unsafe bool AreLastScheduledSeedsValid()
        {
            for (var i = 0; i < _batchTasksScratch.Length; i++)
            {
                var view = _batchTasksScratch[i].TileView;
                if (view.SlotCells == null)
                {
                    return false;
                }

                var matchedTaskTile = false;
                foreach (var kvp in _dynamicTiles)
                {
                    var dyn = kvp.Value;
                    if (!dyn.SlotCells.IsCreated || dyn.SlotCells.Length == 0)
                    {
                        continue;
                    }

                    var slotBasePtr = (GroundFlowSlotCell*)dyn.SlotCells.GetUnsafeReadOnlyPtr();
                    if (view.SlotCells != slotBasePtr)
                    {
                        continue;
                    }

                    if (!_lruPool.IsPinned(kvp.Key))
                    {
                        return false;
                    }

                    if (view.Density != null)
                    {
                        if (!dyn.Density.IsCreated || dyn.Density.Length == 0)
                        {
                            return false;
                        }

                        var densityPtr = (byte*)dyn.Density.GetUnsafeReadOnlyPtr();
                        if (view.Density != densityPtr)
                        {
                            return false;
                        }
                    }

                    matchedTaskTile = true;
                    break;
                }

                if (!matchedTaskTile)
                {
                    return false;
                }
            }

            for (var i = 0; i < _seedScratch.Length; i++)
            {
                var seed = _seedScratch[i];
                if (seed.HasDynamicNeighbor == 0)
                {
                    if (seed.NeighborCellPtr != null)
                    {
                        return false;
                    }

                    continue;
                }

                if (seed.NeighborCellPtr == null)
                {
                    return false;
                }

                var matchedNeighbor = false;
                foreach (var kvp in _dynamicTiles)
                {
                    var dyn = kvp.Value;
                    if (!dyn.SlotCells.IsCreated || dyn.SlotCells.Length == 0)
                    {
                        continue;
                    }

                    var basePtr = (GroundFlowSlotCell*)dyn.SlotCells.GetUnsafeReadOnlyPtr();
                    var endPtr = basePtr + dyn.SlotCells.Length;
                    if (seed.NeighborCellPtr >= basePtr && seed.NeighborCellPtr < endPtr)
                    {
                        if (!_lruPool.IsPinned(kvp.Key))
                        {
                            return false;
                        }

                        matchedNeighbor = true;
                        break;
                    }
                }

                if (!matchedNeighbor)
                {
                    return false;
                }
            }

            return true;
        }

        internal bool TryGetSpanIntegrationCell(
            float3 worldPos,
            int goalSlot,
            out ushort integrationCost,
            out float2 flowDirXZ,
            out byte localIslandId
        )
        {
            integrationCost = BurstGroundTileIntegrateJob.UnreachableCost;
            flowDirXZ = float2.zero;
            localIslandId = 0;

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

            localIslandId = st.Spans[spanIdx].LocalIslandId;
            var clampedSlot = math.clamp(goalSlot, 0, SlotCount - 1);
            if (!_dynamicTiles.TryGetValue(tileCoord, out var dyn))
            {
                return false;
            }

            var cell = dyn.SlotCells[clampedSlot * st.Spans.Length + spanIdx];
            integrationCost = cell.IntegrationCost;
            flowDirXZ = math.normalizesafe(new float2(cell.FlowX, cell.FlowZ), float2.zero);
            return true;
        }

        internal bool HasSlotPortalDistance(int goalSlot, float3 worldPos)
        {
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

            var clampedSlot = math.clamp(goalSlot, 0, SlotCount - 1);
            return _slotIslandDistances[clampedSlot].ContainsKey((tileCoord, st.Spans[spanIdx].LocalIslandId));
        }

        internal int DijkstraSlotCursor => _dijkstraSlotCursor;
        internal uint PortalGraphVersion => _portalGraphVersion;

        public int LruEvictionsThisFrame => _lruPool.EvictionsThisFrame;
        public int PortalCount => _portals.IsCreated ? _portals.Length : 0;
        public NativeParallelHashMap<int2, GroundTileBurstView>.ReadOnly BurstTileViewsReadOnly =>
            _burstTileViews.AsReadOnly();
        public long StaticMemoryBytes => _totalStaticBytes + (_portals.IsCreated ? (long)_portals.Length * 64L : 0L);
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
            _portals = new NativeList<GroundPortal>(256, Allocator.Persistent);
            _seedScratch = new NativeList<GroundTileSeed>(256, Allocator.Persistent);
            _burstTileViews = new NativeParallelHashMap<int2, GroundTileBurstView>(256, Allocator.Persistent);
            _activeDensityTiles = new NativeList<int2>(64, Allocator.Persistent);
            _densityMaxScratch = new NativeList<byte>(64, Allocator.Persistent);
            _portalChangedScratch = new NativeArray<byte>(1, Allocator.Persistent);
            _batchTasksScratch = new NativeList<GroundTileIntegrateTask>(
                CrowdScratchPool.SlotCount,
                Allocator.Persistent
            );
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
                _slotIslandDistances[s] = new Dictionary<(int2, byte), ushort>(1024);
                _slotBestPortalToGoal[s] = new Dictionary<(int2, byte), int>(1024);
            }

            // Pre-allocate managed entry wrappers to keep runtime tile activation and destruction 0 B GC
            var prewarmDynamic = math.min(512, math.max(64, _caps.GroundMaxLruTiles));
            for (var i = 0; i < prewarmDynamic; i++)
            {
                _freeDynamicTileEntries.Push(new DynamicTileEntry());
            }

            for (var i = 0; i < 64; i++)
            {
                _freeStaticTileEntries.Push(new StaticTileEntry());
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
            CompletePendingFieldJobs();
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

            var wasPortalsDirty = _portalsDirty;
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

            if (!wasPortalsDirty)
            {
                UpdatePortalsIncrementallyForTiles(_extractTargetsScratch);
                _portalsDirty = false;
            }
            else
            {
                _portalsDirty = true;
            }

            _portalGraphVersion++;
        }

        public void BeginFrame()
        {
            _frameCounter++;
            _newTileExtractedThisFrame = false;
            _surrogateMissingSlotMaskThisFrame = 0;
            _lruPool.ResetFrameEvictions();
            _requestedTileSlotMasks.Clear();
        }

        public void RequestTileActive(int2 tileCoord, byte slotMask = 0x1F)
        {
            if (!_staticTiles.TryGetValue(tileCoord, out var st))
            {
                ExtractStaticTile(tileCoord);
                _staticTiles.TryGetValue(tileCoord, out st);
                _newTileExtractedThisFrame = true;
            }

            if (_requestedTileSlotMasks.TryGetValue(tileCoord, out var existingMask))
            {
                _requestedTileSlotMasks[tileCoord] = (byte)(existingMask | slotMask);
            }
            else
            {
                _requestedTileSlotMasks[tileCoord] = slotMask;
            }

            if (_dynamicTiles.ContainsKey(tileCoord))
            {
                _lruPool.TryGetAndTouch(tileCoord, out _);
            }

            if (st != null && st.LocalIslandCount > 0 && slotMask != 0)
            {
                if (st.SurrogateCheckedPortalVersion != _portalGraphVersion)
                {
                    st.SurrogateCheckedPortalVersion = _portalGraphVersion;
                    st.SurrogateCheckedSlotMask = 0;
                }

                var uncheckedSlots = (byte)(slotMask & ~st.SurrogateCheckedSlotMask);
                if (uncheckedSlots != 0)
                {
                    // Narrow surrogate trigger strictly to slots that actually have an unreached island in this tile.
                    for (var s = 0; s < SlotCount; s++)
                    {
                        var slotBit = (byte)(1 << s);
                        if ((uncheckedSlots & slotBit) == 0)
                        {
                            continue;
                        }

                        var distMap = _slotIslandDistances[s];
                        var anyMissing = false;
                        for (byte li = 0; li < st.LocalIslandCount; li++)
                        {
                            if (!distMap.ContainsKey((tileCoord, li)))
                            {
                                anyMissing = true;
                                break;
                            }
                        }

                        if (anyMissing)
                        {
                            _surrogateMissingSlotMaskThisFrame |= slotBit;
                        }
                        else if ((_slotHasGoalSeedMask & slotBit) != 0 && distMap.Count > 0)
                        {
                            // All local islands in this tile are already resolved in a goal-seeded distMap at current _portalGraphVersion.
                            st.SurrogateCheckedSlotMask |= slotBit;
                        }
                    }
                }
            }
        }

        public void MarkTileDensityStamped(int2 tileCoord)
        {
            if (_dynamicTiles.TryGetValue(tileCoord, out var dyn))
            {
                dyn.HasNonZeroDensity = 1;
                if (_activeDensityTileSet.Add(tileCoord))
                {
                    _activeDensityTiles.Add(tileCoord);
                }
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
                var next = (byte)(cur + 4);
                dyn.Density[spanIdx] = next;
                dyn.HasNonZeroDensity = 1;
                if (next > dyn.MaxDensity)
                {
                    dyn.MaxDensity = next;
                }

                if (_activeDensityTileSet.Add(tileCoord))
                {
                    _activeDensityTiles.Add(tileCoord);
                }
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

        private bool _pendingDecayHasPortals;
        private int _pendingDecayDensityCount;

        public JobHandle ScheduleDecayDensitiesAndUpdatePortalEma(JobHandle dependency = default)
        {
            var hasPortals = _portals.IsCreated && _portals.Length > 0;
            var densityCount = _activeDensityTiles.IsCreated ? _activeDensityTiles.Length : 0;
            _pendingDecayHasPortals = hasPortals;
            _pendingDecayDensityCount = densityCount;
            if (!hasPortals && densityCount == 0)
            {
                return dependency;
            }

            var viewsRo = _burstTileViews.AsReadOnly();
            JobHandle dep = dependency;
            if (hasPortals)
            {
                _portalChangedScratch[0] = 0;
                dep = new BurstGroundPortalEmaJob
                {
                    Portals = _portals.AsArray(),
                    TileViews = viewsRo,
                    EmaAlpha = PortalEmaAlpha,
                    ThresholdRho0 = PortalCongestionThresholdRho0,
                    SlopeK = PortalCongestionSlopeK,
                    MaxMultiplier = PortalCongestionMaxMultiplier,
                    OutAnyChanged = _portalChangedScratch,
                }.Schedule(dep);
            }

            if (densityCount > 0)
            {
                if (_densityMaxScratch.Length < densityCount)
                {
                    _densityMaxScratch.ResizeUninitialized(densityCount);
                }

                dep = new BurstGroundDecayDensityJob
                {
                    TargetTiles = _activeDensityTiles.AsArray(),
                    TileViews = viewsRo,
                    OutMaxDensity = _densityMaxScratch.AsArray().GetSubArray(0, densityCount),
                }.Schedule(densityCount, 8, dep);
            }

            return dep;
        }

        public void CompleteDecayDensitiesAndUpdatePortalEma()
        {
            var hasPortals = _pendingDecayHasPortals;
            var densityCount = _pendingDecayDensityCount;
            _pendingDecayHasPortals = false;
            _pendingDecayDensityCount = 0;

            if (hasPortals && _portalChangedScratch[0] != 0)
            {
                _portalGraphVersion++;
            }

            if (densityCount > 0)
            {
                var writeIdx = 0;
                for (var i = 0; i < densityCount; i++)
                {
                    var tile = _activeDensityTiles[i];
                    var maxD = _densityMaxScratch[i];
                    if (_dynamicTiles.TryGetValue(tile, out var dyn) && maxD > 0)
                    {
                        dyn.MaxDensity = maxD;
                        dyn.HasNonZeroDensity = 1;
                        _activeDensityTiles[writeIdx++] = tile;
                    }
                    else
                    {
                        if (dyn != null)
                        {
                            dyn.MaxDensity = 0;
                            dyn.HasNonZeroDensity = 0;
                        }

                        _activeDensityTileSet.Remove(tile);
                    }
                }

                _activeDensityTiles.ResizeUninitialized(writeIdx);
            }
        }

        public void DecayDensitiesAndUpdatePortalEma()
        {
            ScheduleDecayDensitiesAndUpdatePortalEma().Complete();
            CompleteDecayDensitiesAndUpdatePortalEma();
        }

        public void UpdateFields(
            CrowdGoalSlotManager goalManager,
            int tileRebuildBudget,
            bool allowAmortizedDensityRefresh = true,
            int activeSlotMask = 0
        )
        {
            ScheduleUpdateFields(
                    goalManager,
                    tileRebuildBudget,
                    allowAmortizedDensityRefresh,
                    activeSlotMask,
                    synchronousWaveFlush: true
                )
                .Complete();
            CompletePendingFieldJobs();
        }

        public JobHandle ScheduleUpdateFields(
            CrowdGoalSlotManager goalManager,
            int tileRebuildBudget,
            bool allowAmortizedDensityRefresh = true,
            int activeSlotMask = 0,
            JobHandle dependency = default,
            bool synchronousWaveFlush = false
        )
        {
            CompletePendingFieldJobs();
            if (_portalsDirty)
            {
                RebuildPortalGraph();
                Array.Clear(_slotInterDijkstraVersions, 0, _slotInterDijkstraVersions.Length);
                _slotHasGoalSeedMask = 0;
            }

            if (goalManager.ActiveGoalCount == 0)
            {
                return dependency;
            }

            // Determine which logical slots need maintenance this frame (0 means all active goal slots)
            var effectiveSlotMask = activeSlotMask;
            if (effectiveSlotMask == 0)
            {
                effectiveSlotMask = 1 << CrowdGoalSlotManager.AllGoalsSlot;
                for (var s = 1; s < SlotCount; s++)
                {
                    if (goalManager.TryGetSlotGoal(s, out _))
                    {
                        effectiveSlotMask |= 1 << s;
                    }
                }
            }

            // Ensure goal tiles are extracted and requested for their own assigned slot (plus slot 0 if used)
            var activeGoals = goalManager.ActiveGoalsArray;
            for (var i = 0; i < activeGoals.Length; i++)
            {
                var gTile = WorldToTile(activeGoals[i].Position);
                var gSlotMask = (byte)((1 << activeGoals[i].AssignedSlot) | (effectiveSlotMask & 1));
                RequestTileActive(gTile, gSlotMask);
            }

            // Recompute inter-tile portal Dijkstra only when goal tile assignments or portal graph actually change;
            // when only newly requested unreachable islands need surrogates on an already-current slot, resolve
            // surrogates incrementally for that slot alone without re-running full-map Dijkstra on other slots.
            // Round-robin via _dijkstraSlotCursor prevents slot 0 from starving slots 1..4 when dijkstraLimit == 1.
            var dijkstraLimit = allowAmortizedDensityRefresh ? SlotCount : 1;
            var dijkstraRan = 0;
            var startSlot = _dijkstraSlotCursor % SlotCount;
            for (var offset = 0; offset < SlotCount && dijkstraRan < dijkstraLimit; offset++)
            {
                var slot = (startSlot + offset) % SlotCount;
                if (
                    (effectiveSlotMask & (1 << slot)) != 0
                    && (slot == CrowdGoalSlotManager.AllGoalsSlot || goalManager.TryGetSlotGoal(slot, out _))
                )
                {
                    var goalTileHash = ComputeSlotGoalTileHash(slot, goalManager);
                    var interVer = HashVersion(goalTileHash, _portalGraphVersion, 1u);
                    var versionMismatch = _slotInterDijkstraVersions[slot] != interVer;
                    var slotBit = (byte)(1 << slot);
                    var slotHadMissing = (_surrogateMissingSlotMaskThisFrame & slotBit) != 0;
                    if (_newTileExtractedThisFrame || versionMismatch)
                    {
                        var seededGoal = ComputeInterTilePortalFieldForSlot(slot, goalManager);
                        if (seededGoal)
                        {
                            _slotHasGoalSeedMask |= slotBit;
                            _slotInterDijkstraVersions[slot] = interVer;
                            MarkRequestedTilesSurrogateChecked(slot, slotBit);
                        }
                        else
                        {
                            _slotHasGoalSeedMask = (byte)(_slotHasGoalSeedMask & ~slotBit);
                            _slotInterDijkstraVersions[slot] = 0u;
                        }

                        _dijkstraSlotCursor = (slot + 1) % SlotCount;
                        dijkstraRan++;
                    }
                    else if (slotHadMissing)
                    {
                        var resolved = ResolveMissingSurrogatesForSlot(slot, goalManager);
                        if (resolved)
                        {
                            MarkRequestedTilesSurrogateChecked(slot, slotBit);
                        }

                        _dijkstraSlotCursor = (slot + 1) % SlotCount;
                        dijkstraRan++;
                    }
                }
            }

            // Separate version-dirty tiles (must rebuild up to budget) from congested density-only tiles (smoothly time-sliced 1/frame).
            // Defer EnsureDynamicTile until after budget selection so unselected requested tiles do not allocate NativeArrays.
            _rebuildCandidates.Clear();
            _densityCandidates.Clear();
            foreach (var kvp in _requestedTileSlotMasks)
            {
                var tileCoord = kvp.Key;
                var tileSlotMask = kvp.Value & effectiveSlotMask;
                if (tileSlotMask == 0 || !_staticTiles.TryGetValue(tileCoord, out var st) || st.Spans.Length == 0)
                {
                    continue;
                }

                if (!_dynamicTiles.TryGetValue(tileCoord, out var dyn))
                {
                    _rebuildCandidates.Add(tileCoord);
                    continue;
                }

                var needsVersionRebuild = false;
                for (var s = 0; s < SlotCount; s++)
                {
                    if ((tileSlotMask & (1 << s)) == 0 || (s > 0 && !goalManager.TryGetSlotGoal(s, out _)))
                    {
                        continue;
                    }

                    var slotSeedVer = IsTileNearSlotGoal(tileCoord, s, goalManager)
                        ? goalManager.GetSlotVersion(s)
                        : _slotInterDijkstraVersions[s];
                    var targetVer = HashVersion(slotSeedVer, _portalGraphVersion, st.Version);
                    if (dyn.IntegratedSlotVersions[s] != targetVer)
                    {
                        needsVersionRebuild = true;
                        break;
                    }
                }

                if (needsVersionRebuild)
                {
                    _rebuildCandidates.Add(tileCoord);
                }
                else if (allowAmortizedDensityRefresh && dyn.MaxDensity >= MinCongestedPostDecayDensity)
                {
                    _densityCandidates.Add(tileCoord);
                }
            }

            var budget = math.min(_rebuildCandidates.Count, math.max(1, tileRebuildBudget));
            if (budget > 0)
            {
                // Partial top-K selection by min active slot distance (O(N*budget) instead of O(N^2))
                SelectClosestTilesToFront(_rebuildCandidates, budget, goalManager);
            }

            // Smoothly time-slice at most 1 genuinely congested density-only tile per frame to eliminate periodic p95 spikes
            var selectedCount = budget;
            if (
                allowAmortizedDensityRefresh
                && _densityCandidates.Count > 0
                && selectedCount < math.max(1, tileRebuildBudget)
            )
            {
                var pickIdx = _densityRefreshCursor % _densityCandidates.Count;
                _densityRefreshCursor = (_densityRefreshCursor + 1) & 0x3FFFFFFF;
                var pickedTile = _densityCandidates[pickIdx];
                if (selectedCount < _rebuildCandidates.Count)
                {
                    _rebuildCandidates[selectedCount] = pickedTile;
                }
                else
                {
                    _rebuildCandidates.Add(pickedTile);
                }

                selectedCount++;
            }

            if (selectedCount == 0)
            {
                return dependency;
            }

            // Schedule all selected tile-slot integrations in distance-ring order in a single asynchronous Burst sequence job.
            // Downstream tiles resolve upstream border costs directly on the worker via GroundTileSeed.NeighborCellPtr.
            if (selectedCount > 1)
            {
                SortPrefixByMinDistance(_rebuildCandidates, selectedCount, goalManager);
            }

            _batchTasksScratch.Clear();
            _seedScratch.Clear();
            _waveTargetsScratch.Clear();

            // Pass 1: Pre-allocate and pin all wave destination tiles before any seed pointers are captured.
            for (var i = 0; i < selectedCount; i++)
            {
                var tileCoord = _rebuildCandidates[i];
                if (!_staticTiles.TryGetValue(tileCoord, out var st) || st.Spans.Length == 0)
                {
                    continue;
                }

                if (TryEnsureDynamicTile(tileCoord, st, pin: true, out var dyn) && dyn != null)
                {
                    _waveTargetsScratch.Add((tileCoord, st, dyn));
                }
            }

            // Pass 2: Build seeds, pin upstream neighbor sources, and enqueue integration tasks (no further LRU evictions).
            for (var i = 0; i < _waveTargetsScratch.Count; i++)
            {
                var (tileCoord, st, dyn) = _waveTargetsScratch[i];
                if (!_burstTileViews.TryGetValue(tileCoord, out var view))
                {
                    continue;
                }

                var tileSlotMask = _requestedTileSlotMasks.TryGetValue(tileCoord, out var reqMask)
                    ? reqMask & effectiveSlotMask
                    : effectiveSlotMask;
                for (var s = 0; s < SlotCount; s++)
                {
                    if ((tileSlotMask & (1 << s)) == 0 || (s > 0 && !goalManager.TryGetSlotGoal(s, out _)))
                    {
                        continue;
                    }

                    var slotSeedVer = IsTileNearSlotGoal(tileCoord, s, goalManager)
                        ? goalManager.GetSlotVersion(s)
                        : _slotInterDijkstraVersions[s];
                    var targetVer = HashVersion(slotSeedVer, _portalGraphVersion, st.Version);
                    if (
                        dyn.IntegratedSlotVersions[s] == targetVer
                        && (!allowAmortizedDensityRefresh || dyn.MaxDensity < MinCongestedPostDecayDensity)
                    )
                    {
                        continue;
                    }

                    var seedStart = _seedScratch.Length;
                    BuildSeedsForTileSlot(st, dyn, s, goalManager);
                    var seedCount = _seedScratch.Length - seedStart;

                    _batchTasksScratch.Add(
                        new GroundTileIntegrateTask
                        {
                            TileView = view,
                            SlotIndex = s,
                            SeedStart = seedStart,
                            SeedCount = seedCount,
                            ScratchSlotIndex = 0,
                            IsClearTile = (byte)(st.IsClearTile != 0 && dyn.HasNonZeroDensity == 0 ? 1 : 0),
                        }
                    );
                    dyn.IntegratedSlotVersions[s] = targetVer;
                }
            }

            if (_batchTasksScratch.Length > 0)
            {
                return ScheduleGroundIntegrateSequence(dependency);
            }

            _lruPool.UnpinAll();
            return dependency;
        }

        private bool IsTileNearSlotGoal(int2 tileCoord, int slot, CrowdGoalSlotManager goalManager)
        {
            if (slot == CrowdGoalSlotManager.AllGoalsSlot)
            {
                var goals = goalManager.ActiveGoalsArray;
                for (var i = 0; i < goals.Length; i++)
                {
                    var gt = WorldToTile(goals[i].Position);
                    if (math.abs(tileCoord.x - gt.x) <= 1 && math.abs(tileCoord.y - gt.y) <= 1)
                    {
                        return true;
                    }
                }

                return false;
            }

            if (goalManager.TryGetSlotGoal(slot, out var g))
            {
                var gt = WorldToTile(g.Position);
                return math.abs(tileCoord.x - gt.x) <= 1 && math.abs(tileCoord.y - gt.y) <= 1;
            }

            return false;
        }

        private uint ComputeSlotGoalTileHash(int slot, CrowdGoalSlotManager goalManager)
        {
            uint h = 2166136261u;
            if (slot == CrowdGoalSlotManager.AllGoalsSlot)
            {
                var goals = goalManager.ActiveGoalsArray;
                for (var i = 0; i < goals.Length; i++)
                {
                    var t = WorldToTile(goals[i].Position);
                    h = (h ^ (uint)t.x) * 16777619u;
                    h = (h ^ (uint)t.y) * 16777619u;
                }
            }
            else if (goalManager.TryGetSlotGoal(slot, out var g))
            {
                var t = WorldToTile(g.Position);
                h = (h ^ (uint)t.x) * 16777619u;
                h = (h ^ (uint)t.y) * 16777619u;
            }

            return h == 0u ? 1u : h;
        }

        private void SortPrefixByMinDistance(List<int2> tiles, int count, CrowdGoalSlotManager goalManager)
        {
            for (var i = 1; i < count; i++)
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

        private JobHandle _lastIntegrateHandle;

        private JobHandle ScheduleGroundIntegrateSequence(JobHandle dependency)
        {
            _lastIntegrateHandle = new BurstGroundTileIntegrateSequenceJob
            {
                TileDim = _tileDim,
                MaxStepVoxels = _maxStepVoxels,
                MaxDropVoxels = _maxDropVoxels,
                Tasks = _batchTasksScratch.AsArray(),
                AllSeeds = _seedScratch.AsArray(),
                ScratchPoolRaw = _scratchPool.GroundBuffer,
            }.Schedule(dependency);
            return _lastIntegrateHandle;
        }

        public void CompletePendingFieldJobs()
        {
            _lastIntegrateHandle.Complete();
            _lruPool.UnpinAll();
        }

        internal void PrewarmBurst()
        {
            var emptyTasks = new NativeArray<GroundTileIntegrateTask>(0, Allocator.TempJob);
            var emptySeeds = new NativeArray<GroundTileSeed>(0, Allocator.TempJob);
            try
            {
                new BurstGroundTileIntegrateSequenceJob
                {
                    TileDim = _tileDim,
                    MaxStepVoxels = _maxStepVoxels,
                    MaxDropVoxels = _maxDropVoxels,
                    Tasks = emptyTasks,
                    AllSeeds = emptySeeds,
                    ScratchPoolRaw = _scratchPool.GroundBuffer,
                }
                    .Schedule()
                    .Complete();
            }
            finally
            {
                emptyTasks.Dispose();
                emptySeeds.Dispose();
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
                if (portalHold.HeldPortalId < 0 || portalHold.HeldPortalId >= _portals.Length)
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
                    var wy = _volume.Origin.y + (sp.Y + 0.5f) * _volume.VoxelSize;
                    var wz = _volume.Origin.z + (tileCoord.y * _tileDim + lz + 0.5f) * _volume.VoxelSize;
                    destination.Add((new float3(wx, wy, wz), dir, c.IntegrationCost * 0.1f * _volume.VoxelSize));
                }
            }
        }

        public void WarmAllStaticTilesForOverlay(CrowdGoalSlotManager goalManager, int maxTiles = 256)
        {
            if (goalManager.ActiveGoalCount == 0 || _staticTiles.Count == 0)
            {
                return;
            }

            var requested = 0;
            foreach (var kvp in _staticTiles)
            {
                if (requested >= maxTiles)
                {
                    break;
                }

                if (kvp.Value.Spans.Length > 0)
                {
                    RequestTileActive(kvp.Key);
                    requested++;
                }
            }

            if (requested > 0)
            {
                // Run multiple passes so neighbor-seeded wavefront propagates completely across all active tiles
                var passes = math.clamp(requested, 2, 16);
                for (var p = 0; p < passes; p++)
                {
                    UpdateFields(goalManager, tileRebuildBudget: requested, allowAmortizedDensityRefresh: false);
                }
            }
        }

        public bool TryResolveGoal(
            float3 requestedGoal,
            float3 referenceOrigin,
            int snapRadiusCells,
            int maxVerticalSnapCells,
            out float3 resolvedGoal,
            out bool isNearestFallback
        )
        {
            resolvedGoal = requestedGoal;
            isNearestFallback = false;

            if (_portalsDirty)
            {
                RebuildPortalGraph();
            }
            else if (_globalIslandsDirty)
            {
                RebuildGlobalIslandIds();
            }

            var ro = _volume.AsReadOnly();
            var hasRefIsland = false;
            var refGlobalIsland = -1;
            if (TryFindNearestSpan(referenceOrigin, out var refTile, out var refSpan))
            {
                hasRefIsland = _globalIslandIds.TryGetValue((refTile, refSpan.LocalIslandId), out refGlobalIsland);
            }

            var reqVoxel = ro.WorldToVoxel(requestedGoal);
            var hRadius = math.max(0, snapRadiusCells);
            var vRadius = math.max(0, maxVerticalSnapCells);
            var maxHRadiusMetersSq = ((hRadius + 0.5f) * _volume.VoxelSize) * ((hRadius + 0.5f) * _volume.VoxelSize);
            var maxVDeltaMeters = (vRadius + 0.5f) * _volume.VoxelSize;

            if (ro.IsVoxelInBounds(reqVoxel))
            {
                var bestExactDistSq = float.MaxValue;
                var foundExact = false;
                var bestExactPos = float3.zero;

                var minTile = VoxelToTile(reqVoxel - new int3(hRadius, 0, hRadius));
                var maxTile = VoxelToTile(reqVoxel + new int3(hRadius, 0, hRadius));
                for (var tz = minTile.y; tz <= maxTile.y; tz++)
                {
                    for (var tx = minTile.x; tx <= maxTile.x; tx++)
                    {
                        var tc = new int2(tx, tz);
                        if (!_staticTiles.TryGetValue(tc, out var st) || st.Spans.Length == 0)
                        {
                            continue;
                        }

                        for (var i = 0; i < st.Spans.Length; i++)
                        {
                            var sp = st.Spans[i];
                            if (sp.BaseCost >= 255)
                            {
                                continue;
                            }

                            if (
                                hasRefIsland
                                && (
                                    !_globalIslandIds.TryGetValue((tc, sp.LocalIslandId), out var spGid)
                                    || spGid != refGlobalIsland
                                )
                            )
                            {
                                continue;
                            }

                            var wp = ComputeSpanWorldCenter(tc, in sp);
                            var dy = math.abs(wp.y - requestedGoal.y);
                            if (dy > maxVDeltaMeters)
                            {
                                continue;
                            }

                            var dx = wp.x - requestedGoal.x;
                            var dz = wp.z - requestedGoal.z;
                            var hDistSq = dx * dx + dz * dz;
                            if (hDistSq > maxHRadiusMetersSq)
                            {
                                continue;
                            }

                            var dSq = hDistSq + dy * dy * 4f;
                            if (dSq < bestExactDistSq)
                            {
                                bestExactDistSq = dSq;
                                bestExactPos = wp;
                                foundExact = true;
                            }
                        }
                    }
                }

                if (foundExact)
                {
                    resolvedGoal = bestExactPos;
                    isNearestFallback = false;
                    return true;
                }
            }

            // Fallback: pick nearest reachable walkable span on referenceOrigin's island across all static tiles
            var bestFallbackDistSq = float.MaxValue;
            var bestFallbackPos = float3.zero;
            var foundFallback = false;

            foreach (var kvp in _staticTiles)
            {
                var tc = kvp.Key;
                var st = kvp.Value;
                for (var i = 0; i < st.Spans.Length; i++)
                {
                    var sp = st.Spans[i];
                    if (sp.BaseCost >= 255)
                    {
                        continue;
                    }

                    if (
                        hasRefIsland
                        && (
                            !_globalIslandIds.TryGetValue((tc, sp.LocalIslandId), out var spGid)
                            || spGid != refGlobalIsland
                        )
                    )
                    {
                        continue;
                    }

                    var wp = ComputeSpanWorldCenter(tc, in sp);
                    var dSq = math.distancesq(wp, requestedGoal);
                    if (dSq < bestFallbackDistSq)
                    {
                        bestFallbackDistSq = dSq;
                        bestFallbackPos = wp;
                        foundFallback = true;
                    }
                }
            }

            if (!foundFallback && hasRefIsland)
            {
                foreach (var kvp in _staticTiles)
                {
                    var tc = kvp.Key;
                    var st = kvp.Value;
                    for (var i = 0; i < st.Spans.Length; i++)
                    {
                        var sp = st.Spans[i];
                        if (sp.BaseCost >= 255)
                        {
                            continue;
                        }

                        var wp = ComputeSpanWorldCenter(tc, in sp);
                        var dSq = math.distancesq(wp, requestedGoal);
                        if (dSq < bestFallbackDistSq)
                        {
                            bestFallbackDistSq = dSq;
                            bestFallbackPos = wp;
                            foundFallback = true;
                        }
                    }
                }
            }

            if (!foundFallback)
            {
                return false;
            }

            resolvedGoal = bestFallbackPos;
            isNearestFallback = true;
            return true;
        }

        private float3 ComputeSpanWorldCenter(int2 tileCoord, in GroundSpanStatic sp)
        {
            var lx = sp.ColumnIndex % _tileDim;
            var lz = sp.ColumnIndex / _tileDim;
            return new float3(
                _volume.Origin.x + (tileCoord.x * _tileDim + lx + 0.5f) * _volume.VoxelSize,
                _volume.Origin.y + (sp.Y + 0.5f) * _volume.VoxelSize,
                _volume.Origin.z + (tileCoord.y * _tileDim + lz + 0.5f) * _volume.VoxelSize
            );
        }

        private bool TryFindNearestSpan(float3 worldPos, out int2 outTile, out GroundSpanStatic outSpan)
        {
            var voxel = _volume.AsReadOnly().WorldToVoxel(worldPos);
            var tile = VoxelToTile(voxel);
            if (_staticTiles.TryGetValue(tile, out var st) && st.Spans.Length > 0)
            {
                var idx = FindSpanInStaticTile(st, voxel);
                if (idx >= 0)
                {
                    outTile = tile;
                    outSpan = st.Spans[idx];
                    return true;
                }
            }

            var bestDistSq = float.MaxValue;
            outTile = default;
            outSpan = default;
            var found = false;
            foreach (var kvp in _staticTiles)
            {
                var tc = kvp.Key;
                var entry = kvp.Value;
                for (var i = 0; i < entry.Spans.Length; i++)
                {
                    var sp = entry.Spans[i];
                    if (sp.BaseCost >= 255)
                    {
                        continue;
                    }

                    var dSq = math.distancesq(ComputeSpanWorldCenter(tc, in sp), worldPos);
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        outTile = tc;
                        outSpan = sp;
                        found = true;
                    }
                }
            }

            return found;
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

                            var nb = FindSymmetricSpanInArrays(spansArr, colStart, colCount, nx, nz, uSpan.Y);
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
                StaticTileEntry entry;
                if (_staticTiles.TryGetValue(tileCoord, out var oldTile))
                {
                    _totalStaticBytes -= oldTile.StaticBytes;
                    nextVersion = oldTile.Version + 1u;
                    oldTile.Dispose();
                    entry = oldTile;
                }
                else
                {
                    entry = _freeStaticTileEntries.Count > 0 ? _freeStaticTileEntries.Pop() : new StaticTileEntry();
                }

                entry.TileCoord = tileCoord;
                entry.Spans = spansArr;
                entry.ColumnStart = colStart;
                entry.ColumnCount = colCount;
                entry.MaxLayers = res.MaxLayers;
                entry.IsClearTile = res.IsClearTile;
                entry.LocalIslandCount = res.LocalIslandCount;
                entry.Version = nextVersion;
                entry.SurrogateCheckedPortalVersion = 0u;
                entry.SurrogateCheckedSlotMask = 0;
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
                    dyn != null && dyn.SlotCells.Length > 0 ? (GroundFlowSlotCell*)dyn.SlotCells.GetUnsafePtr() : null,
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
            _freePortalSlots.Clear();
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

            RebuildGlobalIslandIds();
            _portalsDirty = false;
            _portalGraphVersion++;
        }

        private void RebuildGlobalIslandIds()
        {
            _globalIslandIds.Clear();
            foreach (var kvp in _globalIslandMembers)
            {
                kvp.Value.Clear();
            }

            _globalIslandQueueScratch.Clear();
            var nextGlobalId = 1;
            var queue = _globalIslandQueueScratch;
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
                    if (!_globalIslandMembers.TryGetValue(gid, out var members))
                    {
                        members = new List<(int2 Tile, byte LocalIsland)>(4);
                        _globalIslandMembers[gid] = members;
                    }

                    _globalIslandIds[key] = gid;
                    members.Add(key);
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
                            if (p.CanCrossAtoB == 0 || p.CanCrossBtoA == 0)
                            {
                                continue;
                            }

                            p.GlobalIslandId = gid;
                            _portals[pid] = p;
                            var other =
                                math.all(p.TileA == cur.Tile) && p.LocalIslandA == cur.LocalIsland
                                    ? (p.TileB, p.LocalIslandB)
                                    : (p.TileA, p.LocalIslandA);
                            if (!_globalIslandIds.ContainsKey(other))
                            {
                                _globalIslandIds[other] = gid;
                                members.Add(other);
                                queue.Enqueue(other);
                            }
                        }
                    }
                }
            }

            var totalGlobalIslands = math.max(16, nextGlobalId - 1);
            _dijkstraReachedIslandsScratch.EnsureCapacity(totalGlobalIslands);
            _dijkstraSurrogateIslandsScratch.EnsureCapacity(totalGlobalIslands);
            _globalIslandsDirty = false;
        }

        // Incremental O(dirtyTiles) portal update on dynamic destruction to avoid full-map 256+ tile portal rebuilds on Frame 0.
        private void UpdatePortalsIncrementallyForTiles(NativeList<int2> dirtyTiles)
        {
            _dirtyTileSetScratch.Clear();
            _removedPortalIdScratch.Clear();
            for (var i = 0; i < dirtyTiles.Length; i++)
            {
                _dirtyTileSetScratch.Add(dirtyTiles[i]);
            }

            // 1. Detach and recycle portals touching any dirty tile from dirty tiles and their 4 cardinal neighbors
            for (var i = 0; i < dirtyTiles.Length; i++)
            {
                var tile = dirtyTiles[i];
                DetachPortalsTouchingDirtySet(tile);
                DetachPortalsTouchingDirtySet(tile + new int2(1, 0));
                DetachPortalsTouchingDirtySet(tile + new int2(-1, 0));
                DetachPortalsTouchingDirtySet(tile + new int2(0, 1));
                DetachPortalsTouchingDirtySet(tile + new int2(0, -1));
            }

            // 2. Re-extract only the unique borders adjacent to dirty tiles
            for (var i = 0; i < dirtyTiles.Length; i++)
            {
                var tile = dirtyTiles[i];
                if (!_staticTiles.TryGetValue(tile, out var st) || st.Spans.Length == 0)
                {
                    continue;
                }

                var posX = tile + new int2(1, 0);
                if (_staticTiles.TryGetValue(posX, out var stPosX) && stPosX.Spans.Length > 0)
                {
                    ExtractBorderPortals(tile, st, posX, stPosX, alongZ: true);
                }

                var negX = tile + new int2(-1, 0);
                if (
                    !_dirtyTileSetScratch.Contains(negX)
                    && _staticTiles.TryGetValue(negX, out var stNegX)
                    && stNegX.Spans.Length > 0
                )
                {
                    ExtractBorderPortals(negX, stNegX, tile, st, alongZ: true);
                }

                var posZ = tile + new int2(0, 1);
                if (_staticTiles.TryGetValue(posZ, out var stPosZ) && stPosZ.Spans.Length > 0)
                {
                    ExtractBorderPortals(tile, st, posZ, stPosZ, alongZ: false);
                }

                var negZ = tile + new int2(0, -1);
                if (
                    !_dirtyTileSetScratch.Contains(negZ)
                    && _staticTiles.TryGetValue(negZ, out var stNegZ)
                    && stNegZ.Spans.Length > 0
                )
                {
                    ExtractBorderPortals(negZ, stNegZ, tile, st, alongZ: false);
                }

                // Inherit neighbor GlobalIslandId for newly rebuilt local islands immediately (full BFS deferred to TryResolveGoal)
                for (byte li = 0; li < st.LocalIslandCount; li++)
                {
                    var key = (tile, li);
                    if (_islandToPortals.TryGetValue(key, out var pList))
                    {
                        for (var pi = 0; pi < pList.Count; pi++)
                        {
                            var p = _portals[pList[pi]];
                            var other =
                                math.all(p.TileA == tile) && p.LocalIslandA == li
                                    ? (p.TileB, p.LocalIslandB)
                                    : (p.TileA, p.LocalIslandA);
                            if (_globalIslandIds.TryGetValue(other, out var nbGid))
                            {
                                _globalIslandIds[key] = nbGid;
                                break;
                            }
                        }
                    }
                }
            }

            _globalIslandsDirty = true;
        }

        private void DetachPortalsTouchingDirtySet(int2 tile)
        {
            if (!_staticTiles.TryGetValue(tile, out var st))
            {
                return;
            }

            var maxScan = math.max((int)st.LocalIslandCount, 8);
            for (var li = 0; li < maxScan; li++)
            {
                var key = (tile, (byte)li);
                if (!_islandToPortals.TryGetValue(key, out var pList) || pList.Count == 0)
                {
                    continue;
                }

                for (var idx = pList.Count - 1; idx >= 0; idx--)
                {
                    var pid = pList[idx];
                    var p = _portals[pid];
                    if (_dirtyTileSetScratch.Contains(p.TileA) || _dirtyTileSetScratch.Contains(p.TileB))
                    {
                        pList.RemoveAt(idx);
                        if (_removedPortalIdScratch.Add(pid))
                        {
                            p.CanCrossAtoB = 0;
                            p.CanCrossBtoA = 0;
                            p.AgentCountThisFrame = 0;
                            _portals[pid] = p;
                            _freePortalSlots.Push(pid);
                        }
                    }
                }
            }
        }

        private void ExtractBorderPortals(int2 tileA, StaticTileEntry stA, int2 tileB, StaticTileEntry stB, bool alongZ)
        {
            _pairAccumulatorScratch.Clear();
            var pairAccumulator = _pairAccumulatorScratch;
            for (var i = 0; i < _tileDim; i++)
            {
                var ax = alongZ ? _tileDim - 1 : i;
                var az = alongZ ? i : _tileDim - 1;
                var bx = alongZ ? 0 : i;
                var bz = alongZ ? i : 0;

                var colA = az * _tileDim + ax;
                var startA = stA.ColumnStart[colA];
                var countA = stA.ColumnCount[colA];
                var colB = bz * _tileDim + bx;
                var startB = stB.ColumnStart[colB];
                var countB = stB.ColumnCount[colB];

                for (var ka = 0; ka < countA; ka++)
                {
                    var idxA = startA + ka;
                    var spA = stA.Spans[idxA];
                    for (var kb = 0; kb < countB; kb++)
                    {
                        var idxB = startB + kb;
                        var spB = stB.Spans[idxB];
                        var dyAB = spB.Y - spA.Y;
                        var canAB = dyAB <= _maxStepVoxels && dyAB >= -_maxDropVoxels ? (byte)1 : (byte)0;
                        var canBA = -dyAB <= _maxStepVoxels && -dyAB >= -_maxDropVoxels ? (byte)1 : (byte)0;
                        if (canAB == 0 && canBA == 0)
                        {
                            continue;
                        }

                        var pair = (spA.LocalIslandId, spB.LocalIslandId);
                        var worldPos = new float3(
                            _volume.Origin.x + (tileA.x * _tileDim + ax + (alongZ ? 1.0f : 0.5f)) * _volume.VoxelSize,
                            _volume.Origin.y + ((spA.Y + spB.Y) * 0.5f) * _volume.VoxelSize,
                            _volume.Origin.z + (tileA.y * _tileDim + az + (alongZ ? 0.5f : 1.0f)) * _volume.VoxelSize
                        );
                        if (!pairAccumulator.TryGetValue(pair, out var acc))
                        {
                            pairAccumulator[pair] = (1, idxA, idxB, worldPos, canAB, canBA);
                        }
                        else
                        {
                            var nextCount = acc.Count + 1;
                            var midA = (nextCount & 1) == 0 ? idxA : acc.MidSpanA;
                            var midB = (nextCount & 1) == 0 ? idxB : acc.MidSpanB;
                            pairAccumulator[pair] = (
                                nextCount,
                                midA,
                                midB,
                                acc.SumPos + worldPos,
                                (byte)(acc.CanAtoB | canAB),
                                (byte)(acc.CanBtoA | canBA)
                            );
                        }
                    }
                }
            }

            foreach (var kvp in pairAccumulator)
            {
                var acc = kvp.Value;
                var hasFree = _freePortalSlots.Count > 0;
                var pid = hasFree ? _freePortalSlots.Pop() : _portals.Length;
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
                    CanCrossAtoB = acc.CanAtoB,
                    CanCrossBtoA = acc.CanBtoA,
                };
                if (hasFree)
                {
                    _portals[pid] = portal;
                }
                else
                {
                    _portals.Add(portal);
                }

                AddIslandPortalLink((tileA, kvp.Key.IslandA), pid);
                AddIslandPortalLink((tileB, kvp.Key.IslandB), pid);
            }
        }

        private int FindSymmetricSpanInArrays(
            NativeArray<GroundSpanStatic> spans,
            NativeArray<int> colStart,
            NativeArray<byte> colCount,
            int lx,
            int lz,
            short fromY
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
                var absDy = math.abs(spans[idx].Y - fromY);
                if (absDy > _maxStepVoxels)
                {
                    continue;
                }

                if (absDy < bestAbsDy)
                {
                    bestAbsDy = absDy;
                    bestIdx = idx;
                }
            }

            return bestIdx;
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

        private void ClearSlotSurrogateChecked(int slot)
        {
            var clearSlotMask = (byte)~(1 << slot);
            foreach (var kvp in _staticTiles)
            {
                kvp.Value.SurrogateCheckedSlotMask &= clearSlotMask;
            }
        }

        private void MarkRequestedTilesSurrogateChecked(int slot, byte slotBit)
        {
            var clearSlotMask = (byte)~slotBit;
            var hasGoalSeed = (_slotHasGoalSeedMask & slotBit) != 0;
            var distMap = _slotIslandDistances[slot];
            foreach (var reqKvp in _requestedTileSlotMasks)
            {
                if ((reqKvp.Value & slotBit) == 0)
                {
                    continue;
                }

                if (!_staticTiles.TryGetValue(reqKvp.Key, out var reqSt) || reqSt.LocalIslandCount == 0)
                {
                    continue;
                }

                if (reqSt.SurrogateCheckedPortalVersion != _portalGraphVersion)
                {
                    reqSt.SurrogateCheckedPortalVersion = _portalGraphVersion;
                    reqSt.SurrogateCheckedSlotMask = 0;
                }

                if (!hasGoalSeed)
                {
                    reqSt.SurrogateCheckedSlotMask &= clearSlotMask;
                    continue;
                }

                var allResolved = true;
                for (byte li = 0; li < reqSt.LocalIslandCount; li++)
                {
                    if (!distMap.ContainsKey((reqKvp.Key, li)))
                    {
                        allResolved = false;
                        break;
                    }
                }

                if (allResolved)
                {
                    reqSt.SurrogateCheckedSlotMask |= slotBit;
                }
                else
                {
                    reqSt.SurrogateCheckedSlotMask &= clearSlotMask;
                }
            }
        }

        private bool ComputeInterTilePortalFieldForSlot(int slot, CrowdGoalSlotManager goalManager)
        {
            var distMap = _slotIslandDistances[slot];
            var bestPortalMap = _slotBestPortalToGoal[slot];
            distMap.Clear();
            bestPortalMap.Clear();
            ClearSlotSurrogateChecked(slot);

            _dijkstraGoalsScratch.Clear();
            _dijkstraReachedIslandsScratch.Clear();
            _dijkstraPqScratch.Clear();
            var goalPositions = _dijkstraGoalsScratch;
            var reachedGlobalIslands = _dijkstraReachedIslandsScratch;
            var pq = _dijkstraPqScratch;
            var seededGoalCount = 0;

            if (slot == CrowdGoalSlotManager.AllGoalsSlot)
            {
                var goals = goalManager.ActiveGoalsArray;
                for (var i = 0; i < goals.Length; i++)
                {
                    if (
                        SeedGoalIsland(
                            goals[i].Position,
                            distMap,
                            bestPortalMap,
                            reachedGlobalIslands,
                            pq,
                            goalPositions
                        )
                    )
                    {
                        seededGoalCount++;
                    }
                }
            }
            else if (goalManager.TryGetSlotGoal(slot, out var singleGoal))
            {
                if (
                    SeedGoalIsland(singleGoal.Position, distMap, bestPortalMap, reachedGlobalIslands, pq, goalPositions)
                )
                {
                    seededGoalCount++;
                }
            }

            // 1. Run inter-tile Dijkstra from live goals FIRST so newly opened bridges override any stale island IDs
            var baseTileStepCost = _tileDim * BurstGroundTileIntegrateJob.CardinalCostBase;
            DrainPortalDijkstraHeap(distMap, bestPortalMap, pq, baseTileStepCost);

            // 2. Island Surrogate Resolution (3-stage expanding scan 16m -> 48m -> all):
            // Only for active requested tile-islands that remained unreachable from the goal via live portals.
            if (goalPositions.Count > 0)
            {
                _dijkstraSurrogateIslandsScratch.Clear();
                foreach (var rId in reachedGlobalIslands)
                {
                    _dijkstraSurrogateIslandsScratch.Add(rId);
                }

                PopulateUnreachedSurrogates(
                    slot,
                    distMap,
                    bestPortalMap,
                    _dijkstraSurrogateIslandsScratch,
                    pq,
                    goalPositions,
                    baseTileStepCost
                );
            }

            return seededGoalCount > 0;
        }

        private bool ResolveMissingSurrogatesForSlot(int slot, CrowdGoalSlotManager goalManager)
        {
            var distMap = _slotIslandDistances[slot];
            var slotBit = (byte)(1 << slot);
            if ((_slotHasGoalSeedMask & slotBit) == 0 || distMap.Count == 0)
            {
                // Slot has no goal-seeded portal distances yet; run full solve instead.
                var seeded = ComputeInterTilePortalFieldForSlot(slot, goalManager);
                if (seeded)
                {
                    _slotHasGoalSeedMask |= slotBit;
                }
                else
                {
                    _slotHasGoalSeedMask = (byte)(_slotHasGoalSeedMask & ~slotBit);
                    _slotInterDijkstraVersions[slot] = 0u;
                }

                return seeded;
            }

            var bestPortalMap = _slotBestPortalToGoal[slot];
            _dijkstraGoalsScratch.Clear();
            _dijkstraPqScratch.Clear();
            _dijkstraSurrogateIslandsScratch.Clear();
            var goalPositions = _dijkstraGoalsScratch;
            if (slot == CrowdGoalSlotManager.AllGoalsSlot)
            {
                var goals = goalManager.ActiveGoalsArray;
                for (var i = 0; i < goals.Length; i++)
                {
                    goalPositions.Add(goals[i].Position);
                }
            }
            else if (goalManager.TryGetSlotGoal(slot, out var singleGoal))
            {
                goalPositions.Add(singleGoal.Position);
            }

            if (goalPositions.Count == 0)
            {
                return false;
            }

            // Pre-exclude the goal's global island(s) identically to ComputeInterTilePortalFieldForSlot
            // so a directed-unreached tile inside the goal island never injects surrogate distance 0 over real distances.
            if (_globalIslandsDirty)
            {
                RebuildGlobalIslandIds();
            }

            var ro = _volume.AsReadOnly();
            for (var i = 0; i < goalPositions.Count; i++)
            {
                var gVoxel = ro.WorldToVoxel(goalPositions[i]);
                var gTile = VoxelToTile(gVoxel);
                if (_staticTiles.TryGetValue(gTile, out var gSt) && gSt.Spans.Length > 0)
                {
                    var gSpanIdx = FindSpanInStaticTile(gSt, gVoxel);
                    if (
                        gSpanIdx >= 0
                        && _globalIslandIds.TryGetValue((gTile, gSt.Spans[gSpanIdx].LocalIslandId), out var goalGid)
                    )
                    {
                        _dijkstraSurrogateIslandsScratch.Add(goalGid);
                    }
                }
            }

            var baseTileStepCost = _tileDim * BurstGroundTileIntegrateJob.CardinalCostBase;
            PopulateUnreachedSurrogates(
                slot,
                distMap,
                bestPortalMap,
                _dijkstraSurrogateIslandsScratch,
                _dijkstraPqScratch,
                goalPositions,
                baseTileStepCost
            );
            return true;
        }

        private void PopulateUnreachedSurrogates(
            int slot,
            Dictionary<(int2 Tile, byte LocalIsland), ushort> distMap,
            Dictionary<(int2 Tile, byte LocalIsland), int> bestPortalMap,
            HashSet<int> resolvedSurrogateIslands,
            List<((int2 Tile, byte Island) Key, ushort Dist)> pq,
            List<float3> goalPositions,
            int baseTileStepCost
        )
        {
            var slotBit = (byte)(1 << slot);
            foreach (var reqKvp in _requestedTileSlotMasks)
            {
                if ((reqKvp.Value & slotBit) == 0)
                {
                    continue;
                }

                var reqTile = reqKvp.Key;
                if (!_staticTiles.TryGetValue(reqTile, out var st) || st.LocalIslandCount == 0)
                {
                    continue;
                }

                for (byte li = 0; li < st.LocalIslandCount; li++)
                {
                    var key = (reqTile, li);
                    if (distMap.ContainsKey(key))
                    {
                        continue;
                    }

                    if (_globalIslandsDirty)
                    {
                        RebuildGlobalIslandIds();
                    }

                    if (!_globalIslandIds.TryGetValue(key, out var gid))
                    {
                        // Defensive re-sync if _globalIslandIds missed a static tile; never fabricate dist=0 for an unknown island.
                        RebuildGlobalIslandIds();
                        if (!_globalIslandIds.TryGetValue(key, out gid))
                        {
                            continue;
                        }
                    }

                    if (!resolvedSurrogateIslands.Add(gid))
                    {
                        continue;
                    }

                    var surrogate = FindSurrogateTileInIsland(gid, reqTile, goalPositions);
                    if (surrogate.HasValue && !distMap.ContainsKey(surrogate.Value))
                    {
                        distMap[surrogate.Value] = 0;
                        bestPortalMap[surrogate.Value] = -1;
                        PushPortalHeap(pq, (surrogate.Value, 0));
                    }
                }
            }

            if (pq.Count > 0)
            {
                DrainPortalDijkstraHeap(distMap, bestPortalMap, pq, baseTileStepCost);
            }
        }

        private void DrainPortalDijkstraHeap(
            Dictionary<(int2 Tile, byte LocalIsland), ushort> distMap,
            Dictionary<(int2 Tile, byte LocalIsland), int> bestPortalMap,
            List<((int2 Tile, byte Island) Key, ushort Dist)> pq,
            int baseTileStepCost
        )
        {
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
                    var curIsA = math.all(p.TileA == cur.Item1) && p.LocalIslandA == cur.Item2;
                    // Reverse Dijkstra from goal: agent travels from 'other' into 'cur'
                    if (curIsA ? p.CanCrossBtoA == 0 : p.CanCrossAtoB == 0)
                    {
                        continue;
                    }

                    var other = curIsA ? (p.TileB, p.LocalIslandB) : (p.TileA, p.LocalIslandA);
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

        private bool SeedGoalIsland(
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
                return false;
            }

            var spanIdx = FindSpanInStaticTile(st, voxel);
            if (spanIdx < 0)
            {
                return false;
            }

            var key = (tile, st.Spans[spanIdx].LocalIslandId);
            distMap[key] = 0;
            bestPortalMap[key] = -1;
            PushPortalHeap(pq, (key, 0));
            if (_globalIslandsDirty)
            {
                RebuildGlobalIslandIds();
            }

            if (_globalIslandIds.TryGetValue(key, out var gid))
            {
                reachedGlobalIslands.Add(gid);
            }

            return true;
        }

        private (int2 Tile, byte Island)? FindSurrogateTileInIsland(
            int targetGlobalIslandId,
            int2 originTile,
            List<float3> goalPositions
        )
        {
            if (!_globalIslandMembers.TryGetValue(targetGlobalIslandId, out var members) || members.Count == 0)
            {
                return null;
            }

            if (members.Count == 1)
            {
                return members[0];
            }

            var originWorld = TileCenterWorld(originTile);
            for (var stage = 0; stage < SurrogateStageRadiiSq.Length; stage++)
            {
                var rSq = SurrogateStageRadiiSq[stage];
                (int2 Tile, byte Island)? best = null;
                var bestGoalDistSq = float.MaxValue;
                for (var m = 0; m < members.Count; m++)
                {
                    var member = members[m];
                    var center = TileCenterWorld(member.Tile);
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
                            best = member;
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

        private bool TryEnsureDynamicTile(int2 tileCoord, StaticTileEntry st, bool pin, out DynamicTileEntry? dyn)
        {
            if (_dynamicTiles.TryGetValue(tileCoord, out var existing))
            {
                _lruPool.TryGetAndTouch(tileCoord, out _);
                if (pin)
                {
                    _lruPool.Pin(tileCoord);
                }

                dyn = existing;
                return true;
            }

            var spanCount = st.Spans.Length;
            var expectedBytes = (long)spanCount * SlotCount * 4L + spanCount;
            _evictedScratch.Clear();
            if (!_lruPool.TryTouchOrInsert(tileCoord, payloadIndex: 0, expectedBytes, pin, _evictedScratch))
            {
                dyn = null;
                return false;
            }

            for (var i = 0; i < _evictedScratch.Count; i++)
            {
                var evKey = _evictedScratch[i].Key;
                if (_dynamicTiles.TryGetValue(evKey, out var evicted))
                {
                    evicted.Dispose();
                    _dynamicTiles.Remove(evKey);
                    _freeDynamicTileEntries.Push(evicted);
                    if (_staticTiles.TryGetValue(evKey, out var evSt))
                    {
                        UpdateBurstTileView(evKey, evSt, null);
                    }
                }
            }

            var created = _freeDynamicTileEntries.Count > 0 ? _freeDynamicTileEntries.Pop() : new DynamicTileEntry();
            created.TileCoord = tileCoord;
            created.SpanCount = spanCount;
            created.SlotCells = new NativeArray<GroundFlowSlotCell>(spanCount * SlotCount, Allocator.Persistent);
            created.Density = new NativeArray<byte>(spanCount, Allocator.Persistent);
            created.HasNonZeroDensity = 0;
            created.MaxDensity = 0;
            Array.Clear(created.IntegratedSlotVersions, 0, SlotCount);
            var initUnreachable = new GroundFlowSlotCell
            {
                IntegrationCost = BurstGroundTileIntegrateJob.UnreachableCost,
                FlowX = 0,
                FlowZ = 0,
            };
            for (var k = 0; k < created.SlotCells.Length; k++)
            {
                created.SlotCells[k] = initUnreachable;
            }

            _dynamicTiles[tileCoord] = created;
            UpdateBurstTileView(tileCoord, st, created);
            dyn = created;
            return true;
        }

        private void BuildSeedsForTileSlot(
            StaticTileEntry st,
            DynamicTileEntry dyn,
            int slot,
            CrowdGoalSlotManager goalManager
        )
        {
            var initialSeedLen = _seedScratch.Length;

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

            // 2. Per-span border seeding from neighboring tiles using exact neighbor cost when integrated or coarse portal cost otherwise
            var distMap = _slotIslandDistances[slot];
            var baseTileStepCost = _tileDim * BurstGroundTileIntegrateJob.CardinalCostBase;
            var staticIslandSeededMask = default(IslandMask256);
            var dynamicIslandSeededMask = default(IslandMask256);
            for (var si = initialSeedLen; si < _seedScratch.Length; si++)
            {
                var li = st.Spans[_seedScratch[si].LocalSpanIndex].LocalIslandId;
                staticIslandSeededMask.Set(li);
            }

            var hasStaticSeed = _seedScratch.Length > initialSeedLen;
            SeedBorderSpansFromNeighborTile(
                st,
                dyn,
                slot,
                new int2(1, 0),
                distMap,
                baseTileStepCost,
                ref staticIslandSeededMask,
                ref dynamicIslandSeededMask,
                ref hasStaticSeed
            );
            SeedBorderSpansFromNeighborTile(
                st,
                dyn,
                slot,
                new int2(-1, 0),
                distMap,
                baseTileStepCost,
                ref staticIslandSeededMask,
                ref dynamicIslandSeededMask,
                ref hasStaticSeed
            );
            SeedBorderSpansFromNeighborTile(
                st,
                dyn,
                slot,
                new int2(0, 1),
                distMap,
                baseTileStepCost,
                ref staticIslandSeededMask,
                ref dynamicIslandSeededMask,
                ref hasStaticSeed
            );
            SeedBorderSpansFromNeighborTile(
                st,
                dyn,
                slot,
                new int2(0, -1),
                distMap,
                baseTileStepCost,
                ref staticIslandSeededMask,
                ref dynamicIslandSeededMask,
                ref hasStaticSeed
            );

            for (byte li = 0; li < st.LocalIslandCount; li++)
            {
                var islandKey = (st.TileCoord, li);
                if (!distMap.TryGetValue(islandKey, out var myDist))
                {
                    continue;
                }

                var isStaticallySeeded = staticIslandSeededMask.Has(li);
                var hasDynamicCandidate = dynamicIslandSeededMask.Has(li);
                var islandHasStaticSeed = isStaticallySeeded;
                var islandHasPortalFallback = false;
                if (!isStaticallySeeded && _islandToPortals.TryGetValue(islandKey, out var pList))
                {
                    var fallbackFlag = hasDynamicCandidate ? (byte)1 : (byte)0;
                    for (var i = 0; i < pList.Count; i++)
                    {
                        var p = _portals[pList[i]];
                        var isA = math.all(p.TileA == st.TileCoord) && p.LocalIslandA == li;
                        if (isA ? p.CanCrossAtoB == 0 : p.CanCrossBtoA == 0)
                        {
                            continue;
                        }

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
                                    IsIslandFallback = fallbackFlag,
                                }
                            );
                            if (fallbackFlag == 0)
                            {
                                hasStaticSeed = true;
                                islandHasStaticSeed = true;
                            }
                            else
                            {
                                islandHasPortalFallback = true;
                            }
                        }
                    }
                }

                // Surrogate fallback seed when this tile's island was chosen as the closest reachable surrogate in a disconnected island.
                // Evaluated strictly per island so seeds on other islands never suppress an unresolved island's surrogate.
                if (myDist == 0 && !islandHasStaticSeed && st.Spans.Length > 0)
                {
                    var bestSpan = FindSpanClosestToAnyGoal(st, li, slot, goalManager);
                    if (bestSpan >= 0)
                    {
                        var islandHasDynamicOrPortal = hasDynamicCandidate || islandHasPortalFallback;
                        _seedScratch.Add(
                            new GroundTileSeed
                            {
                                LocalSpanIndex = bestSpan,
                                InitialCost = 0,
                                IsIslandFallback = islandHasDynamicOrPortal ? (byte)2 : (byte)0,
                            }
                        );
                    }
                }
            }
        }

        private void SeedBorderSpansFromNeighborTile(
            StaticTileEntry st,
            DynamicTileEntry dyn,
            int slot,
            int2 offset,
            Dictionary<(int2, byte), ushort> distMap,
            int baseTileStepCost,
            ref IslandMask256 staticIslandSeededMask,
            ref IslandMask256 dynamicIslandSeededMask,
            ref bool hasStaticSeed
        )
        {
            var nbTile = st.TileCoord + offset;
            if (!_staticTiles.TryGetValue(nbTile, out var nbSt) || nbSt.Spans.Length == 0)
            {
                return;
            }

            var hasIntegratedNb =
                _dynamicTiles.TryGetValue(nbTile, out var nbDyn) && nbDyn.IntegratedSlotVersions[slot] != 0u;
            var pinnedNb = false;
            var nbSlotBase = slot * nbSt.Spans.Length;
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
                    var addedCost = math.min(
                        BurstGroundTileIntegrateJob.UnreachableCost - 1,
                        stepToHere + congestionPenalty
                    );
                    if (hasIntegratedNb)
                    {
                        if (!pinnedNb)
                        {
                            _lruPool.Pin(nbTile);
                            pinnedNb = true;
                        }

                        unsafe
                        {
                            var nbCellPtr =
                                (GroundFlowSlotCell*)nbDyn!.SlotCells.GetUnsafeReadOnlyPtr() + nbSlotBase + nbSpanIdx;
                            _seedScratch.Add(
                                new GroundTileSeed
                                {
                                    LocalSpanIndex = localSpanIdx,
                                    InitialCost = 0,
                                    OutwardDirX = (sbyte)math.clamp(offset.x, -1, 1),
                                    OutwardDirZ = (sbyte)math.clamp(offset.y, -1, 1),
                                    NeighborCellPtr = nbCellPtr,
                                    NeighborAddedCost = (ushort)addedCost,
                                    HasDynamicNeighbor = 1,
                                    IsIslandFallback = 0,
                                }
                            );
                        }

                        dynamicIslandSeededMask.Set(sp.LocalIslandId);
                    }
                    else
                    {
                        var cand = math.min(BurstGroundTileIntegrateJob.UnreachableCost - 1, nbDist + addedCost);
                        _seedScratch.Add(
                            new GroundTileSeed
                            {
                                LocalSpanIndex = localSpanIdx,
                                InitialCost = (ushort)cand,
                                OutwardDirX = (sbyte)math.clamp(offset.x, -1, 1),
                                OutwardDirZ = (sbyte)math.clamp(offset.y, -1, 1),
                                HasDynamicNeighbor = 0,
                                IsIslandFallback = 0,
                            }
                        );
                        hasStaticSeed = true;
                        staticIslandSeededMask.Set(sp.LocalIslandId);
                    }
                }
            }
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

        private void SelectClosestTilesToFront(List<int2> tiles, int topK, CrowdGoalSlotManager goalManager)
        {
            var limit = math.min(topK, tiles.Count);
            for (var i = 0; i < limit; i++)
            {
                var bestIdx = i;
                var bestDist = GetMinTileActiveDistance(tiles[i], goalManager);
                for (var j = i + 1; j < tiles.Count; j++)
                {
                    var d = GetMinTileActiveDistance(tiles[j], goalManager);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestIdx = j;
                    }
                }

                if (bestIdx != i)
                {
                    (tiles[i], tiles[bestIdx]) = (tiles[bestIdx], tiles[i]);
                }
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
            CompletePendingFieldJobs();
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
            if (_portals.IsCreated)
            {
                _portals.Dispose();
            }

            if (_activeDensityTiles.IsCreated)
            {
                _activeDensityTiles.Dispose();
            }

            if (_densityMaxScratch.IsCreated)
            {
                _densityMaxScratch.Dispose();
            }

            if (_portalChangedScratch.IsCreated)
            {
                _portalChangedScratch.Dispose();
            }

            if (_batchTasksScratch.IsCreated)
            {
                _batchTasksScratch.Dispose();
            }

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
