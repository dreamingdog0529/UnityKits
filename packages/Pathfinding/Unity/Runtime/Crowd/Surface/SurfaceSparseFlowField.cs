using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Pathfinding.Crowd.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Crowd.Surface
{
    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstSurfaceChunkIntegrateJob : IJob
    {
        public const int CardinalStepCost = 10;
        public const int DensityCostScale = 2;
        public const ushort UnreachableDist = ushort.MaxValue;

        public int FaceCount;

        [ReadOnly]
        public NativeArray<SurfaceFaceNodeStatic> Nodes;

        [ReadOnly]
        public NativeArray<byte> Density;

        [ReadOnly]
        public NativeArray<SurfaceChunkSeed> Seeds;

        // W0-4c winner: scalar ushort distance only (2 B/face/slot); 2D hinge unfolding computes smooth direction on query.
        public NativeArray<ushort> SlotDistances;
        public NativeArray<byte> ScratchSlot;

        public void Execute()
        {
            if (FaceCount <= 0)
            {
                return;
            }

            for (var i = 0; i < FaceCount; i++)
            {
                SlotDistances[i] = UnreachableDist;
            }

            if (Seeds.Length == 0)
            {
                return;
            }

            var headsBytes = CrowdDialQueue.BucketCount * 4;
            var faceBytes = FaceCount * 4;
            var bucketHeads = ScratchSlot.GetSubArray(0, headsBytes).Reinterpret<int>(1);
            var dialPrev = ScratchSlot.GetSubArray(headsBytes, faceBytes).Reinterpret<int>(1);
            var dialNext = ScratchSlot.GetSubArray(headsBytes + faceBytes, faceBytes).Reinterpret<int>(1);
            var dialBucket = ScratchSlot.GetSubArray(headsBytes + faceBytes * 2, faceBytes).Reinterpret<int>(1);
            var queue = CrowdDialQueue.Initialize(bucketHeads, dialPrev, dialNext, dialBucket, FaceCount);
            var minSeed = int.MaxValue;
            for (var i = 0; i < Seeds.Length; i++)
            {
                var s = Seeds[i];
                if ((uint)s.LocalFaceIndex >= (uint)FaceCount)
                {
                    continue;
                }

                if (s.InitialDistance < SlotDistances[s.LocalFaceIndex])
                {
                    SlotDistances[s.LocalFaceIndex] = s.InitialDistance;
                    queue.PushOrDecrease(s.LocalFaceIndex, s.InitialDistance);
                    if (s.InitialDistance < minSeed)
                    {
                        minSeed = s.InitialDistance;
                    }
                }
            }

            if (minSeed < int.MaxValue)
            {
                queue.Cursor = minSeed & CrowdDialQueue.BucketMask;
            }

            while (queue.Count > 0)
            {
                var cur = queue.PopMin();
                if (cur < 0)
                {
                    break;
                }

                var curDist = (int)SlotDistances[cur];
                if (curDist >= UnreachableDist)
                {
                    continue;
                }

                var node = Nodes[cur];
                for (var e = 0; e < 4; e++)
                {
                    var nb = node.GetNeighbor(e);
                    if (nb == SurfaceFaceMath.InvalidNeighbor || (nb & SurfaceFaceMath.CrossChunkNeighborFlag) != 0)
                    {
                        continue;
                    }

                    var nbNode = Nodes[nb];
                    if (nbNode.BaseCost >= 255)
                    {
                        continue;
                    }

                    var stepCost = math.max(1, (int)nbNode.BaseCost) + Density[nb] * DensityCostScale;
                    var cand = curDist + stepCost;
                    if (cand < SlotDistances[nb] && cand < UnreachableDist)
                    {
                        SlotDistances[nb] = (ushort)cand;
                        queue.PushOrDecrease(nb, cand);
                    }
                }
            }
        }
    }

    internal sealed class SurfaceSparseFlowField : IDisposable
    {
        public const float GravityMetersPerSecondSq = 9.81f;
        public const float TerminalFallSpeedMetersPerSecond = 20.0f;
        public const float MaxFallLandingScanMeters = 32.0f;
        public const float FootholdResnapRadiusVoxels = 1.5f;
        public const float RaycastNearDistanceMeters = 25.0f;
        public const float RaycastMidDistanceMeters = 60.0f;
        public const int RaycastMidIntervalFrames = 3;
        public const float SurfaceWallNormalYThreshold = 0.7f;
        private const int SlotCount = CrowdGoalSlotManager.SlotCount;

        private sealed class StaticSurfaceChunk
        {
            public int3 ChunkCoord;
            public NativeArray<SurfaceFaceNodeStatic> Nodes;
            public NativeList<SurfaceBorderLink> BorderLinks;
            public FixedList512Bytes<int3> NeighborChunks;
            public uint Version;

            // Exact 16 B/node static accounting
            public long StaticBytes =>
                (Nodes.IsCreated ? (long)Nodes.Length * 16L : 0L)
                + (BorderLinks.IsCreated ? (long)BorderLinks.Length * 20L : 0L);

            public bool TryFindFaceIndex(int localFaceKey, out ushort faceIdx)
            {
                var lo = 0;
                var hi = Nodes.Length - 1;
                while (lo <= hi)
                {
                    var mid = (lo + hi) >> 1;
                    var n = Nodes[mid];
                    var key = (n.PackedLocalCoord << 3) | n.FaceDir;
                    if (key == localFaceKey)
                    {
                        faceIdx = (ushort)mid;
                        return true;
                    }

                    if (key < localFaceKey)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        hi = mid - 1;
                    }
                }

                faceIdx = 0;
                return false;
            }

            public void Dispose()
            {
                if (Nodes.IsCreated)
                {
                    Nodes.Dispose();
                }

                if (BorderLinks.IsCreated)
                {
                    BorderLinks.Dispose();
                }
            }
        }

        private sealed class DynamicSurfaceChunk
        {
            public int3 ChunkCoord;
            public int FaceCount;

            // 2 B/face/slot x 5 slots = 10 B/face (W0-4c ScalarDistanceAnd2DHingeUnfolding)
            public NativeArray<ushort> SlotDistances;
            public NativeArray<byte> Density;
            public uint[] IntegratedSlotVersions = new uint[SlotCount];
            public byte HasNonZeroDensity;
            public byte UsedCoarseSeedMask;

            public long DynamicBytes =>
                (SlotDistances.IsCreated ? (long)SlotDistances.Length * 2L : 0L)
                + (Density.IsCreated ? Density.Length : 0L);

            public void Dispose()
            {
                if (SlotDistances.IsCreated)
                {
                    SlotDistances.Dispose();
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
        private readonly bool _enablePhysicsRaycast;
        private readonly int _physicsLayerMask;

        private readonly Dictionary<int3, StaticSurfaceChunk> _staticChunks = new(512);
        private readonly Dictionary<int3, DynamicSurfaceChunk> _dynamicChunks = new(512);
        private readonly Stack<StaticSurfaceChunk> _freeStaticChunks = new(64);
        private readonly Stack<DynamicSurfaceChunk> _freeDynamicChunks = new(512);
        private readonly CrowdLruPool<int3> _lruPool;
        private readonly List<(int3 Key, int PayloadIndex)> _evictedScratch = new(16);
        private readonly Dictionary<int3, ushort>[] _slotChunkDistances = new Dictionary<int3, ushort>[SlotCount];
        private readonly uint[] _slotInterChunkVersions = new uint[SlotCount];
        private readonly Dictionary<int3, byte> _requestedChunkSlotMasks = new(512);
        private readonly List<int3> _rebuildCandidates = new(512);
        private readonly List<(
            int3 Coord,
            StaticSurfaceChunk Static,
            DynamicSurfaceChunk Dynamic
        )> _waveTargetsScratch = new(64);
        private readonly List<(int3 Chunk, ushort Dist)> _chunkDijkstraPqScratch = new(512);
        private readonly List<(StaticSurfaceChunk Chunk, int Slot)> _pendingInvalidateScratch;
        private bool _newChunkSeenThisFrame;
        private bool _anyDensityDirty;
        private int _lastUpdatedChunkCount;

        // 1-frame delayed batched physics raycast buffers (non-Burst thin layer)
        private NativeArray<RaycastCommand> _rayCommands;
        private NativeArray<RaycastHit> _rayHits;
        private NativeArray<int> _rayAgentIndices;
        private JobHandle _pendingRaycastHandle;
        private int _pendingRaycastCount;
        private int _frameCounter;

        private NativeList<SurfaceChunkSeed> _seedScratch;
        private NativeList<SurfaceChunkIntegrateTask> _batchTasksScratch;
        private NativeList<byte> _batchUsedCoarseScratch;
        private readonly List<(DynamicSurfaceChunk Dyn, int Slot)> _pendingCoarseTargetsScratch;
        private NativeParallelHashMap<int3, SurfaceChunkBurstView> _burstChunkViews;
        private NativeList<int3> _extractTargetsScratch;
        private NativeArray<int3> _extractBatchTargetsScratch;
        private NativeList<SurfaceFaceNodeStatic> _extractNodesScratch;
        private NativeList<ushort> _extractKeyScratch;
        private NativeList<int> _extractCountsScratch;
        private NativeList<SurfaceBorderLink> _linkBordersScratch;
        private NativeList<int> _linkCountsScratch;
        private long _totalStaticBytes;
        private uint _topologyVersion = 1u;
        private bool _disposed;

        public int StaticChunkCount => _staticChunks.Count;
        public int ActiveDynamicChunkCount => _lruPool.ActiveCount;

        internal bool IsDynamicChunkActive(int3 chunkCoord) => _dynamicChunks.ContainsKey(chunkCoord);

        internal bool IsDynamicChunkPinned(int3 chunkCoord) => _lruPool.IsPinned(chunkCoord);

        internal int PinnedDynamicChunkCount => _lruPool.PinnedCount;

        internal unsafe bool AreLastScheduledSeedsValid()
        {
            if (!_batchTasksScratch.IsCreated || !_seedScratch.IsCreated)
            {
                return false;
            }

            for (var i = 0; i < _batchTasksScratch.Length; i++)
            {
                var task = _batchTasksScratch[i];
                if (task.SeedStart < 0 || task.SeedCount < 0 || task.SeedStart + task.SeedCount > _seedScratch.Length)
                {
                    return false;
                }

                var view = task.ChunkView;
                if (view.SlotDistances == null)
                {
                    return false;
                }

                var foundTaskChunk = false;
                foreach (var kvp in _dynamicChunks)
                {
                    var dyn = kvp.Value;
                    if (!dyn.SlotDistances.IsCreated || dyn.SlotDistances.Length <= 0)
                    {
                        continue;
                    }

                    var baseDistPtr = (ushort*)dyn.SlotDistances.GetUnsafeReadOnlyPtr();
                    if (view.SlotDistances != baseDistPtr)
                    {
                        continue;
                    }

                    if (!_lruPool.IsPinned(kvp.Key))
                    {
                        return false;
                    }

                    if (view.Density != null)
                    {
                        if (
                            !dyn.Density.IsCreated
                            || dyn.Density.Length <= 0
                            || view.Density != (byte*)dyn.Density.GetUnsafeReadOnlyPtr()
                        )
                        {
                            return false;
                        }
                    }

                    foundTaskChunk = true;
                    break;
                }

                if (!foundTaskChunk)
                {
                    return false;
                }
            }

            for (var i = 0; i < _seedScratch.Length; i++)
            {
                var seed = _seedScratch[i];
                if (seed.HasDynamicNeighbor == 0)
                {
                    if (seed.NeighborDistPtr != null)
                    {
                        return false;
                    }

                    continue;
                }

                if (seed.NeighborDistPtr == null)
                {
                    return false;
                }

                var foundNeighbor = false;
                foreach (var kvp in _dynamicChunks)
                {
                    var dyn = kvp.Value;
                    if (!dyn.SlotDistances.IsCreated || dyn.SlotDistances.Length <= 0)
                    {
                        continue;
                    }

                    var basePtr = (ushort*)dyn.SlotDistances.GetUnsafeReadOnlyPtr();
                    var endPtr = basePtr + dyn.SlotDistances.Length;
                    if (seed.NeighborDistPtr >= basePtr && seed.NeighborDistPtr < endPtr)
                    {
                        if (_lruPool.IsPinned(kvp.Key))
                        {
                            foundNeighbor = true;
                        }

                        break;
                    }
                }

                if (!foundNeighbor)
                {
                    return false;
                }
            }

            return true;
        }

        internal bool TryGetDynamicChunkSlotState(
            int3 chunkCoord,
            int slot,
            out uint integratedVersion,
            out bool usedCoarseSeed
        )
        {
            integratedVersion = 0u;
            usedCoarseSeed = false;
            var clampedSlot = math.clamp(slot, 0, SlotCount - 1);
            if (!_dynamicChunks.TryGetValue(chunkCoord, out var dyn))
            {
                return false;
            }

            integratedVersion = dyn.IntegratedSlotVersions[clampedSlot];
            usedCoarseSeed = (dyn.UsedCoarseSeedMask & (byte)(1 << clampedSlot)) != 0;
            return true;
        }

        public int MaxLruChunks => _lruPool.MaxEntries;
        public int LastUpdatedChunkCount => _lastUpdatedChunkCount;
        public int LruEvictionsThisFrame => _lruPool.EvictionsThisFrame;
        public long StaticMemoryBytes => _totalStaticBytes;
        public long DynamicMemoryBytes => _lruPool.ActiveBytes;
        public long TotalMemoryBytes => StaticMemoryBytes + DynamicMemoryBytes;
        public NativeParallelHashMap<int3, SurfaceChunkBurstView>.ReadOnly BurstChunkViewsReadOnly =>
            _burstChunkViews.AsReadOnly();

        public SurfaceSparseFlowField(
            VoxelVolumeData volume,
            in AgentProfile profile,
            CrowdScratchPool scratchPool,
            CrowdTierCaps caps,
            bool enablePhysicsRaycast,
            int physicsLayerMask,
            int maxChunkRebuildsPerFrame = CrowdWorldSettings.DefaultMaxSurfaceChunkRebuildsPerFrame
        )
        {
            _volume = volume ?? throw new ArgumentNullException(nameof(volume));
            _profile = profile;
            _scratchPool = scratchPool ?? throw new ArgumentNullException(nameof(scratchPool));
            _caps = caps;
            _enablePhysicsRaycast = enablePhysicsRaycast;
            _physicsLayerMask = physicsLayerMask;

            var maxPendingTasks = math.max(32, math.max(1, maxChunkRebuildsPerFrame) * SlotCount);
            _pendingInvalidateScratch = new List<(StaticSurfaceChunk Chunk, int Slot)>(maxPendingTasks);
            _pendingCoarseTargetsScratch = new List<(DynamicSurfaceChunk Dyn, int Slot)>(maxPendingTasks);

            var maxLruChunks = math.max(16, (int)(_caps.SurfaceLruMaxBytes / (24L * 1024L)));
            _lruPool = new CrowdLruPool<int3>(maxLruChunks, _caps.SurfaceLruMaxBytes);
            _seedScratch = new NativeList<SurfaceChunkSeed>(256, Allocator.Persistent);
            _batchTasksScratch = new NativeList<SurfaceChunkIntegrateTask>(
                CrowdScratchPool.SlotCount,
                Allocator.Persistent
            );
            _batchUsedCoarseScratch = new NativeList<byte>(
                CrowdScratchPool.SlotCount * SlotCount,
                Allocator.Persistent
            );
            _burstChunkViews = new NativeParallelHashMap<int3, SurfaceChunkBurstView>(256, Allocator.Persistent);
            _extractTargetsScratch = new NativeList<int3>(32, Allocator.Persistent);
            _extractBatchTargetsScratch = new NativeArray<int3>(24, Allocator.Persistent);
            _extractNodesScratch = new NativeList<SurfaceFaceNodeStatic>(
                BurstExtractSurfaceChunksBatchJob.MaxFacesPerChunk * 4,
                Allocator.Persistent
            );
            _extractKeyScratch = new NativeList<ushort>(
                BurstExtractSurfaceChunksBatchJob.LocalKeyTableSize * 4,
                Allocator.Persistent
            );
            _extractCountsScratch = new NativeList<int>(32, Allocator.Persistent);
            _linkBordersScratch = new NativeList<SurfaceBorderLink>(
                BurstLinkSurfaceBordersJob.MaxBordersPerChunk * 4,
                Allocator.Persistent
            );
            _linkCountsScratch = new NativeList<int>(32, Allocator.Persistent);
            for (var s = 0; s < SlotCount; s++)
            {
                _slotChunkDistances[s] = new Dictionary<int3, ushort>(512);
            }

            // Pre-allocate managed entry wrappers to keep runtime chunk activation and destruction 0 B GC
            var prewarmDynamic = math.min(512, math.max(64, maxLruChunks));
            for (var i = 0; i < prewarmDynamic; i++)
            {
                _freeDynamicChunks.Push(new DynamicSurfaceChunk());
            }

            for (var i = 0; i < 64; i++)
            {
                _freeStaticChunks.Push(new StaticSurfaceChunk());
            }

            _rayCommands = new NativeArray<RaycastCommand>(256, Allocator.Persistent);
            _rayHits = new NativeArray<RaycastHit>(256, Allocator.Persistent);
            _rayAgentIndices = new NativeArray<int>(256, Allocator.Persistent);
        }

        public void BuildInitialAllStaticChunks()
        {
            var keys = _volume.ChunkMap.GetKeyArray(Allocator.Temp);
            try
            {
                _extractTargetsScratch.Clear();
                for (var i = 0; i < keys.Length; i++)
                {
                    var coord = keys[i];
                    var slot = _volume.ChunkMap[coord];
                    if (slot.DynamicDataIndex >= 0)
                    {
                        _extractTargetsScratch.Add(coord);
                    }
                }

                ExtractStaticChunksBatchBurst(_extractTargetsScratch.AsArray());
            }
            finally
            {
                keys.Dispose();
            }

            LinkAllBorderEdges();
        }

        public void RebuildForChunksWithOneRing(NativeArray<int3> oneRingChunks)
        {
            if (oneRingChunks.Length == 0)
            {
                return;
            }

            CompletePendingFieldJobs();

            _extractTargetsScratch.Clear();
            for (var i = 0; i < oneRingChunks.Length; i++)
            {
                var c = oneRingChunks[i];
                if (_volume.IsChunkInBounds(c))
                {
                    _extractTargetsScratch.Add(c);
                }
            }

            ExtractStaticChunksBatchBurst(_extractTargetsScratch.AsArray());

            for (var i = 0; i < _extractTargetsScratch.Length; i++)
            {
                var c = _extractTargetsScratch[i];
                if (_dynamicChunks.TryGetValue(c, out var dyn))
                {
                    _lruPool.Remove(c, out _);
                    dyn.Dispose();
                    _dynamicChunks.Remove(c);
                }
            }

            // Re-link cross-chunk border edges only for rebuilt one-ring chunks that actually contain surface faces
            var linkCount = 0;
            for (var i = 0; i < _extractTargetsScratch.Length; i++)
            {
                var c = _extractTargetsScratch[i];
                if (_staticChunks.TryGetValue(c, out var st) && st.Nodes.Length > 0)
                {
                    _extractTargetsScratch[linkCount++] = c;
                }
            }

            if (linkCount > 0)
            {
                LinkBorderEdgesBatchBurst(_extractTargetsScratch.AsArray().GetSubArray(0, linkCount));
            }

            _topologyVersion++;
        }

        public void BeginFrame()
        {
            _frameCounter++;
            _newChunkSeenThisFrame = false;
            _lruPool.ResetFrameEvictions();
            _requestedChunkSlotMasks.Clear();
        }

        public void RequestChunkActive(int3 chunkCoord, byte slotMask = 0x1F)
        {
            if (!_volume.IsChunkInBounds(chunkCoord))
            {
                return;
            }

            if (!_staticChunks.ContainsKey(chunkCoord))
            {
                ExtractStaticChunk(chunkCoord);
                if (_staticChunks.TryGetValue(chunkCoord, out var st))
                {
                    LinkBorderEdgesForChunk(st);
                    UpdateBurstChunkView(chunkCoord, st, null);
                }

                _newChunkSeenThisFrame = true;
            }

            if (_requestedChunkSlotMasks.TryGetValue(chunkCoord, out var existingMask))
            {
                _requestedChunkSlotMasks[chunkCoord] = (byte)(existingMask | slotMask);
            }
            else
            {
                _requestedChunkSlotMasks[chunkCoord] = slotMask;
            }

            if (_dynamicChunks.ContainsKey(chunkCoord))
            {
                _lruPool.TryGetAndTouch(chunkCoord, out _);
            }
        }

        public void StampAgentDensity(float3 worldPos, float3 surfaceNormal)
        {
            if (!TryFindClosestFace(worldPos, surfaceNormal, out var chunkCoord, out var faceIdx, out _))
            {
                return;
            }

            if (!_dynamicChunks.TryGetValue(chunkCoord, out var dyn) || (uint)faceIdx >= (uint)dyn.Density.Length)
            {
                return;
            }

            var cur = dyn.Density[faceIdx];
            if (cur < 250)
            {
                dyn.Density[faceIdx] = (byte)(cur + 4);
                dyn.HasNonZeroDensity = 1;
                _anyDensityDirty = true;
            }
        }

        public void DecayDensities()
        {
            if (!_anyDensityDirty)
            {
                return;
            }

            var anyRemaining = false;
            foreach (var kvp in _dynamicChunks)
            {
                var dyn = kvp.Value;
                if (dyn.HasNonZeroDensity == 0)
                {
                    continue;
                }

                byte any = 0;
                for (var i = 0; i < dyn.Density.Length; i++)
                {
                    var d = (byte)(dyn.Density[i] >> 1);
                    dyn.Density[i] = d;
                    any |= d;
                }

                dyn.HasNonZeroDensity = any != 0 ? (byte)1 : (byte)0;
                if (any != 0)
                {
                    anyRemaining = true;
                }
            }

            _anyDensityDirty = anyRemaining;
        }

        public void UpdateFields(
            CrowdGoalSlotManager goalManager,
            int chunkRebuildBudget,
            bool allowAmortizedDensityRefresh = true,
            int activeSlotMask = 0
        )
        {
            ScheduleUpdateFields(
                    goalManager,
                    chunkRebuildBudget,
                    allowAmortizedDensityRefresh,
                    activeSlotMask,
                    synchronousWaveFlush: true
                )
                .Complete();
            CompletePendingFieldJobs();
        }

        public JobHandle ScheduleUpdateFields(
            CrowdGoalSlotManager goalManager,
            int chunkRebuildBudget,
            bool allowAmortizedDensityRefresh = true,
            int activeSlotMask = 0,
            JobHandle dependency = default,
            bool synchronousWaveFlush = false
        )
        {
            CompletePendingFieldJobs();
            _lastUpdatedChunkCount = 0;
            if (goalManager.ActiveGoalCount == 0)
            {
                return dependency;
            }

            var activeGoals = goalManager.ActiveGoalsArray;
            var ro = _volume.AsReadOnly();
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

            for (var i = 0; i < activeGoals.Length; i++)
            {
                var gc = VoxelMathUnity.VoxelToChunk(ro.WorldToVoxel(activeGoals[i].Position));
                var gSlotMask = (byte)((1 << activeGoals[i].AssignedSlot) | (effectiveSlotMask & 1));
                RequestChunkActive(gc, gSlotMask);
            }

            // Recompute inter-chunk surface distances only when goal chunk assignments or topology actually change
            var updatedSlotMask = 0;
            var interChunkLimit = allowAmortizedDensityRefresh ? SlotCount : 1;
            var interChunkRan = 0;
            for (var s = 0; s < SlotCount && interChunkRan < interChunkLimit; s++)
            {
                if (
                    (effectiveSlotMask & (1 << s)) != 0
                    && (s == CrowdGoalSlotManager.AllGoalsSlot || goalManager.TryGetSlotGoal(s, out _))
                )
                {
                    var goalChunkHash = ComputeSlotGoalChunkHash(s, in ro, goalManager);
                    var interVer = HashVersion(goalChunkHash, _topologyVersion, 1u);
                    if (_newChunkSeenThisFrame || _slotInterChunkVersions[s] != interVer)
                    {
                        ComputeInterChunkDistancesForSlot(s, goalManager);
                        _slotInterChunkVersions[s] = interVer;
                        updatedSlotMask |= 1 << s;
                        interChunkRan++;
                    }
                }
            }

            if (updatedSlotMask != 0)
            {
                RefreshAllBurstChunkViewSlotDistances(updatedSlotMask);
            }

            var densityRefreshTick = allowAmortizedDensityRefresh && _anyDensityDirty && ((_frameCounter & 7) == 0);

            _rebuildCandidates.Clear();
            foreach (var kvp in _requestedChunkSlotMasks)
            {
                var coord = kvp.Key;
                var chunkSlotMask = kvp.Value & effectiveSlotMask;
                if (chunkSlotMask == 0 || !_staticChunks.TryGetValue(coord, out var st) || st.Nodes.Length == 0)
                {
                    continue;
                }

                // Defer EnsureDynamicChunk until after budget selection so unselected chunks do not allocate NativeArrays.
                if (!_dynamicChunks.TryGetValue(coord, out var dyn))
                {
                    _rebuildCandidates.Add(coord);
                    continue;
                }

                var needsAny = false;
                for (var s = 0; s < SlotCount; s++)
                {
                    if ((chunkSlotMask & (1 << s)) == 0 || (s > 0 && !goalManager.TryGetSlotGoal(s, out _)))
                    {
                        continue;
                    }

                    var slotSeedVer = IsChunkNearSlotGoal(coord, s, in ro, goalManager)
                        ? goalManager.GetSlotVersion(s)
                        : _slotInterChunkVersions[s];
                    var targetVer = HashVersion(slotSeedVer, _topologyVersion, st.Version);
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
                    _rebuildCandidates.Add(coord);
                }
            }

            if (_rebuildCandidates.Count == 0)
            {
                return dependency;
            }

            var budget = math.min(_rebuildCandidates.Count, math.max(1, chunkRebuildBudget));
            SelectClosestChunksToFront(_rebuildCandidates, budget, goalManager);
            if (budget > 1)
            {
                SortPrefixChunksByMinDistance(_rebuildCandidates, budget, goalManager);
            }

            // Schedule all selected Surface chunk-slot integrations in distance-ring order in one async Burst sequence job.
            // Downstream chunks read exact upstream border distances directly on the worker via SurfaceChunkSeed.NeighborDistPtr.
            _batchTasksScratch.Clear();
            _batchUsedCoarseScratch.Clear();
            _pendingCoarseTargetsScratch.Clear();
            _seedScratch.Clear();
            _pendingInvalidateScratch.Clear();
            _waveTargetsScratch.Clear();

            // Pass 1: pre-allocate and pin all wave targets up front so no LRU eviction can occur during Pass 2 seed capture.
            for (var i = 0; i < budget; i++)
            {
                var coord = _rebuildCandidates[i];
                if (!_staticChunks.TryGetValue(coord, out var st) || st.Nodes.Length == 0)
                {
                    continue;
                }

                if (TryEnsureDynamicChunk(coord, st, pin: true, out var dyn) && dyn != null)
                {
                    _waveTargetsScratch.Add((coord, st, dyn));
                }
            }

            // Pass 2: build seeds (pinning any live upstream neighbor references) and enqueue integration tasks.
            for (var i = 0; i < _waveTargetsScratch.Count; i++)
            {
                var (coord, st, dyn) = _waveTargetsScratch[i];
                if (!_burstChunkViews.TryGetValue(coord, out var view))
                {
                    continue;
                }

                var chunkSlotMask = _requestedChunkSlotMasks.TryGetValue(coord, out var reqMask)
                    ? reqMask & effectiveSlotMask
                    : effectiveSlotMask;
                var rebuiltAnySlot = false;
                for (var s = 0; s < SlotCount; s++)
                {
                    if ((chunkSlotMask & (1 << s)) == 0 || (s > 0 && !goalManager.TryGetSlotGoal(s, out _)))
                    {
                        continue;
                    }

                    var slotSeedVer = IsChunkNearSlotGoal(coord, s, in ro, goalManager)
                        ? goalManager.GetSlotVersion(s)
                        : _slotInterChunkVersions[s];
                    var targetVer = HashVersion(slotSeedVer, _topologyVersion, st.Version);
                    if (
                        dyn.IntegratedSlotVersions[s] == targetVer
                        && (!densityRefreshTick || dyn.HasNonZeroDensity == 0)
                    )
                    {
                        continue;
                    }

                    var seedStart = _seedScratch.Length;
                    BuildSeedsForChunkSlot(st, dyn, s, goalManager);
                    var seedCount = _seedScratch.Length - seedStart;

                    _batchTasksScratch.Add(
                        new SurfaceChunkIntegrateTask
                        {
                            ChunkView = view,
                            SlotIndex = s,
                            SeedStart = seedStart,
                            SeedCount = seedCount,
                            ScratchSlotIndex = 0,
                        }
                    );
                    _batchUsedCoarseScratch.Add(0);
                    _pendingCoarseTargetsScratch.Add((dyn, s));
                    dyn.IntegratedSlotVersions[s] = targetVer;
                    _pendingInvalidateScratch.Add((st, s));
                    rebuiltAnySlot = true;
                }

                if (rebuiltAnySlot)
                {
                    _lastUpdatedChunkCount++;
                }
            }

            JobHandle resultHandle = dependency;
            if (_batchTasksScratch.Length > 0)
            {
                resultHandle = ScheduleSurfaceIntegrateSequence(dependency);
            }
            else
            {
                _lruPool.UnpinAll();
            }

            return resultHandle;
        }

        private bool IsChunkNearSlotGoal(
            int3 chunkCoord,
            int slot,
            in VoxelVolumeReadOnly ro,
            CrowdGoalSlotManager goalManager
        )
        {
            if (slot == CrowdGoalSlotManager.AllGoalsSlot)
            {
                var goals = goalManager.ActiveGoalsArray;
                for (var i = 0; i < goals.Length; i++)
                {
                    var gc = VoxelMathUnity.VoxelToChunk(ro.WorldToVoxel(goals[i].Position));
                    if (
                        math.abs(chunkCoord.x - gc.x) <= 1
                        && math.abs(chunkCoord.y - gc.y) <= 1
                        && math.abs(chunkCoord.z - gc.z) <= 1
                    )
                    {
                        return true;
                    }
                }

                return false;
            }

            if (goalManager.TryGetSlotGoal(slot, out var g))
            {
                var gc = VoxelMathUnity.VoxelToChunk(ro.WorldToVoxel(g.Position));
                return math.abs(chunkCoord.x - gc.x) <= 1
                    && math.abs(chunkCoord.y - gc.y) <= 1
                    && math.abs(chunkCoord.z - gc.z) <= 1;
            }

            return false;
        }

        private uint ComputeSlotGoalChunkHash(int slot, in VoxelVolumeReadOnly ro, CrowdGoalSlotManager goalManager)
        {
            uint h = 2166136261u;
            if (slot == CrowdGoalSlotManager.AllGoalsSlot)
            {
                var goals = goalManager.ActiveGoalsArray;
                for (var i = 0; i < goals.Length; i++)
                {
                    var c = ResolveGoalSurfaceChunk(in ro, goals[i].Position);
                    h = (h ^ (uint)c.x) * 16777619u;
                    h = (h ^ (uint)c.y) * 16777619u;
                    h = (h ^ (uint)c.z) * 16777619u;
                }
            }
            else if (goalManager.TryGetSlotGoal(slot, out var g))
            {
                var c = ResolveGoalSurfaceChunk(in ro, g.Position);
                h = (h ^ (uint)c.x) * 16777619u;
                h = (h ^ (uint)c.y) * 16777619u;
                h = (h ^ (uint)c.z) * 16777619u;
            }

            return h == 0u ? 1u : h;
        }

        private JobHandle _lastIntegrateHandle;

        private JobHandle ScheduleSurfaceIntegrateSequence(JobHandle dependency)
        {
            _lastIntegrateHandle = new BurstSurfaceChunkIntegrateSequenceJob
            {
                Tasks = _batchTasksScratch.AsArray(),
                AllSeeds = _seedScratch.AsArray(),
                ScratchPoolRaw = _scratchPool.SurfaceBuffer,
                OutUsedCoarseFlags = _batchUsedCoarseScratch.AsArray(),
            }.Schedule(dependency);
            return _lastIntegrateHandle;
        }

        public void CompletePendingFieldJobs()
        {
            _lastIntegrateHandle.Complete();
            ApplyPendingCoarseSeedResults();
            for (var i = 0; i < _pendingInvalidateScratch.Count; i++)
            {
                var (st, slot) = _pendingInvalidateScratch[i];
                InvalidateUpstreamCoarseNeighbors(st, slot);
            }

            _pendingInvalidateScratch.Clear();
            _lruPool.UnpinAll();
        }

        private void ApplyPendingCoarseSeedResults()
        {
            var count = math.min(_pendingCoarseTargetsScratch.Count, _batchUsedCoarseScratch.Length);
            for (var i = 0; i < count; i++)
            {
                var (dyn, slot) = _pendingCoarseTargetsScratch[i];
                if (_batchUsedCoarseScratch[i] != 0)
                {
                    dyn.UsedCoarseSeedMask |= (byte)(1 << slot);
                }
                else
                {
                    dyn.UsedCoarseSeedMask &= (byte)~(1 << slot);
                }
            }

            _pendingCoarseTargetsScratch.Clear();
        }

        internal void PrewarmBurst()
        {
            var emptyTasks = new NativeArray<SurfaceChunkIntegrateTask>(0, Allocator.TempJob);
            var emptySeeds = new NativeArray<SurfaceChunkSeed>(0, Allocator.TempJob);
            var emptyCoarse = new NativeArray<byte>(0, Allocator.TempJob);
            try
            {
                new BurstSurfaceChunkIntegrateSequenceJob
                {
                    Tasks = emptyTasks,
                    AllSeeds = emptySeeds,
                    ScratchPoolRaw = _scratchPool.SurfaceBuffer,
                    OutUsedCoarseFlags = emptyCoarse,
                }
                    .Schedule()
                    .Complete();
            }
            finally
            {
                emptyTasks.Dispose();
                emptySeeds.Dispose();
                emptyCoarse.Dispose();
            }
        }

        // Samples smooth tangent steering direction via W0-4c winning 2D Hinge Unfolding over scalar ushort distances.
        public bool TrySampleFlowWith2DHinge(
            float3 worldPos,
            float3 currentNormal,
            int goalSlot,
            out float3 tangentDirection,
            out float3 faceNormal,
            out float estimatedDistanceMeters,
            out byte nonConnectedEdgeMask
        )
        {
            tangentDirection = float3.zero;
            faceNormal = math.normalizesafe(currentNormal, new float3(0f, 1f, 0f));
            estimatedDistanceMeters = float.MaxValue;
            nonConnectedEdgeMask = 0;

            if (!TryFindClosestFace(worldPos, faceNormal, out var chunkCoord, out var faceIdx, out var st))
            {
                return false;
            }

            var node = st.Nodes[faceIdx];
            faceNormal = (float3)SurfaceFaceMath.FaceNormalInt(node.FaceDir);
            nonConnectedEdgeMask = node.NonConnectedEdgeMask;

            if (!_dynamicChunks.TryGetValue(chunkCoord, out var dyn))
            {
                return false;
            }

            _lruPool.TryGetAndTouch(chunkCoord, out _);
            var clampedSlot = math.clamp(goalSlot, 0, SlotCount - 1);
            var slotBase = clampedSlot * st.Nodes.Length;
            var curDist = dyn.SlotDistances[slotBase + faceIdx];
            if (curDist >= BurstSurfaceChunkIntegrateJob.UnreachableDist)
            {
                return false;
            }

            estimatedDistanceMeters = curDist * 0.1f * _volume.VoxelSize;

            var curAir =
                chunkCoord * VoxelGridCoord.ChunkSize + SurfaceFaceMath.UnpackLocalCoord(node.PackedLocalCoord);
            var curCenter = SurfaceFaceMath.ComputeFaceWorldCenter(
                curAir,
                node.FaceDir,
                _volume.Origin,
                _volume.VoxelSize
            );

            // Evaluate 4 connected edges (local or cross-chunk) using 2D hinge unfolding across 90-degree edges
            var bestNbCenter = curCenter;
            var bestNbNormal = faceNormal;
            var bestNbAir = curAir;
            var bestTotalCost = int.MaxValue;
            var foundLower = false;

            for (var e = 0; e < 4; e++)
            {
                var nbRef = node.GetNeighbor(e);
                if (nbRef == SurfaceFaceMath.InvalidNeighbor)
                {
                    continue;
                }

                if (
                    !TryResolveNeighborInfo(
                        st,
                        dyn,
                        slotBase,
                        clampedSlot,
                        nbRef,
                        out var nbDist,
                        out var nbAir,
                        out var nbFaceDir,
                        out var nbBaseCost
                    )
                )
                {
                    continue;
                }

                if (nbDist >= curDist)
                {
                    continue;
                }

                var totalCost = nbBaseCost + nbDist;
                if (totalCost < bestTotalCost)
                {
                    bestTotalCost = totalCost;
                    bestNbAir = nbAir;
                    bestNbNormal = (float3)SurfaceFaceMath.FaceNormalInt(nbFaceDir);
                    bestNbCenter = SurfaceFaceMath.ComputeFaceWorldCenter(
                        nbAir,
                        nbFaceDir,
                        _volume.Origin,
                        _volume.VoxelSize
                    );
                    foundLower = true;
                }
            }

            if (!foundLower)
            {
                return true;
            }

            // 2D Hinge Unfolding: across a 90-degree corner, aim directly at the shared hinge edge midpoint in current face's tangent plane
            float3 desiredRaw;
            if (math.dot(faceNormal, bestNbNormal) < 0.5f)
            {
                var isInner = math.all(curAir == bestNbAir);
                var sign = isInner ? -0.25f : 0.25f;
                var sharedEdgeMid =
                    (curCenter + bestNbCenter) * 0.5f + (faceNormal + bestNbNormal) * (sign * _volume.VoxelSize);
                desiredRaw = sharedEdgeMid - curCenter;
            }
            else
            {
                desiredRaw = bestNbCenter - curCenter;
            }

            // Project strictly into the current face's tangent plane so corner overshoots never occur
            var projected = desiredRaw - faceNormal * math.dot(desiredRaw, faceNormal);
            tangentDirection = math.normalizesafe(projected, float3.zero);
            return math.lengthsq(tangentDirection) > 1e-4f;
        }

        // Frame-0 foothold validation directly against live VoxelVolumeData (works immediately even before Chamfer completes).
        public SurfaceFootholdResult ValidateFootholdAndResolve(
            float3 position,
            float3 currentNormal,
            ref float3 velocity,
            bool currentlyFalling,
            float deltaTime
        )
        {
            var ro = _volume.AsReadOnly();
            var norm = math.normalizesafe(currentNormal, new float3(0f, 1f, 0f));

            if (!currentlyFalling)
            {
                var airVoxel = ro.WorldToVoxel(position + norm * (_volume.VoxelSize * 0.25f));
                var faceDir = SurfaceFaceMath.DirToFaceDir((int3)math.round(norm));
                var solidVoxel = airVoxel - SurfaceFaceMath.FaceNormalInt(faceDir);
                if (
                    ro.IsVoxelInBounds(airVoxel)
                    && ro.GetCell(airVoxel).IsEmpty
                    && ro.IsVoxelInBounds(solidVoxel)
                    && ro.GetCell(solidVoxel).IsSolid
                )
                {
                    byte edgeMask = 0;
                    var cc = VoxelMathUnity.VoxelToChunk(airVoxel);
                    if (
                        _staticChunks.TryGetValue(cc, out var st)
                        && st.TryFindFaceIndex(
                            SurfaceFaceMath.PackLocalFaceKey(VoxelMathUnity.VoxelToLocal(airVoxel), faceDir),
                            out var fIdx
                        )
                    )
                    {
                        edgeMask = st.Nodes[fIdx].NonConnectedEdgeMask;
                    }

                    return new SurfaceFootholdResult
                    {
                        Position = position,
                        Normal = (float3)SurfaceFaceMath.FaceNormalInt(faceDir),
                        HasFoothold = 1,
                        IsFalling = 0,
                        IsUnreachable = 0,
                        NonConnectedEdgeMask = edgeMask,
                    };
                }

                // Foothold lost (destruction or wrap): attempt 1.5-voxel re-snap to nearest valid live surface face
                if (TryResnapLiveVoxelFace(in ro, position, out var snappedPos, out var snappedNormal))
                {
                    return new SurfaceFootholdResult
                    {
                        Position = snappedPos,
                        Normal = snappedNormal,
                        HasFoothold = 1,
                        IsFalling = 0,
                        IsUnreachable = 0,
                        NonConnectedEdgeMask = 0,
                    };
                }
            }

            // Gravity fall up to 32m downward scan for a +Y floor or valid face
            var fallSpeed = math.min(
                TerminalFallSpeedMetersPerSecond,
                math.max(0f, -velocity.y) + GravityMetersPerSecondSq * deltaTime
            );
            velocity = new float3(velocity.x * 0.85f, -fallSpeed, velocity.z * 0.85f);
            var nextPos = position + velocity * deltaTime;

            var maxScanVoxels = (int)math.ceil(MaxFallLandingScanMeters * _volume.InvVoxelSize);
            var probeVoxel = ro.WorldToVoxel(nextPos);
            var foundLanding = false;
            var landingY = probeVoxel.y;
            for (var dy = 0; dy <= maxScanVoxels; dy++)
            {
                var v = new int3(probeVoxel.x, probeVoxel.y - dy, probeVoxel.z);
                if (!ro.IsVoxelInBounds(v))
                {
                    break;
                }

                var below = v + new int3(0, -1, 0);
                if (ro.GetCell(v).IsEmpty && ro.IsVoxelInBounds(below) && ro.GetCell(below).IsSolid)
                {
                    foundLanding = true;
                    landingY = v.y;
                    break;
                }
            }

            if (!foundLanding)
            {
                velocity = float3.zero;
                return new SurfaceFootholdResult
                {
                    Position = position,
                    Normal = new float3(0f, 1f, 0f),
                    HasFoothold = 0,
                    IsFalling = 0,
                    IsUnreachable = 1,
                    NonConnectedEdgeMask = 0,
                };
            }

            var floorWorldY = _volume.Origin.y + landingY * _volume.VoxelSize;
            if (nextPos.y <= floorWorldY + _volume.VoxelSize * 0.15f)
            {
                velocity = new float3(velocity.x, 0f, velocity.z);
                return new SurfaceFootholdResult
                {
                    Position = new float3(nextPos.x, floorWorldY, nextPos.z),
                    Normal = new float3(0f, 1f, 0f),
                    HasFoothold = 1,
                    IsFalling = 0,
                    IsUnreachable = 0,
                    NonConnectedEdgeMask = 0,
                };
            }

            return new SurfaceFootholdResult
            {
                Position = nextPos,
                Normal = new float3(0f, 1f, 0f),
                HasFoothold = 0,
                IsFalling = 1,
                IsUnreachable = 0,
                NonConnectedEdgeMask = 0,
            };
        }

        public void CancelPendingRaycasts()
        {
            if (_pendingRaycastCount > 0)
            {
                _pendingRaycastHandle.Complete();
                _pendingRaycastCount = 0;
            }
        }

        // 1-frame delayed harvest of batched physics raycast foothold refinements (non-Burst thin layer).
        public void HarvestDelayedPhysicsRaycasts(
            NativeArray<float3> surfacePositions,
            NativeArray<float3> surfaceNormals,
            NativeArray<byte> surfaceActive,
            CrowdMeasurementSink? measurementSink = null,
            long stepId = 0L
        )
        {
            if (!_enablePhysicsRaycast || _pendingRaycastCount <= 0)
            {
                return;
            }

            _pendingRaycastHandle.Complete();
            if (measurementSink != null)
            {
                var drainFrame = Time.frameCount;
                measurementSink.TryExecuteMainInjection(CrowdTraceSite.PostDrainCollect, stepId, drainFrame);
                measurementSink.TryExecuteMainInjection(CrowdTraceSite.FinalDrainControl, stepId, drainFrame);
            }
            var ro = _volume.AsReadOnly();
            var maxSnapDistSq = (_volume.VoxelSize * 0.75f) * (_volume.VoxelSize * 0.75f);
            for (var i = 0; i < _pendingRaycastCount; i++)
            {
                var agentIdx = _rayAgentIndices[i];
                if ((uint)agentIdx >= (uint)surfacePositions.Length || surfaceActive[agentIdx] == 0)
                {
                    continue;
                }

                var hit = _rayHits[i];
                if (hit.distance > 0f)
                {
                    var n = new float3(hit.normal.x, hit.normal.y, hit.normal.z);
                    if (math.lengthsq(n) > 0.25f)
                    {
                        var hitNorm = math.normalize(n);
                        var curPos = surfacePositions[agentIdx];
                        var curNorm = math.normalizesafe(surfaceNormals[agentIdx], hitNorm);
                        var hitPt = new float3(hit.point.x, hit.point.y, hit.point.z);
                        // Project only along the surface normal and never shove an agent inside a solid voxel on sloped meshes
                        if (math.dot(hitNorm, curNorm) > 0.5f && math.distancesq(hitPt, curPos) <= maxSnapDistSq)
                        {
                            var refinedPos = curPos + hitNorm * math.dot(hitPt - curPos, hitNorm);
                            var refAir = ro.WorldToVoxel(refinedPos + hitNorm * (_volume.VoxelSize * 0.25f));
                            var refFaceDir = SurfaceFaceMath.DirToFaceDir((int3)math.round(hitNorm));
                            var refSolid = refAir - SurfaceFaceMath.FaceNormalInt(refFaceDir);
                            if (
                                ro.IsVoxelInBounds(refAir)
                                && ro.GetCell(refAir).IsEmpty
                                && ro.IsVoxelInBounds(refSolid)
                                && ro.GetCell(refSolid).IsSolid
                            )
                            {
                                surfaceNormals[agentIdx] = hitNorm;
                                surfacePositions[agentIdx] = refinedPos;
                            }
                        }
                    }
                }
            }

            _pendingRaycastCount = 0;
        }

        // Schedules batched physics raycasts with 3-stage distance LOD: Near <=25m every frame, Mid 25..60m every 3 frames, Far >60m skipped.
        public void ScheduleDelayedPhysicsRaycasts(
            NativeArray<float3> surfacePositions,
            NativeArray<float3> surfaceNormals,
            NativeArray<byte> surfaceActive,
            int count,
            bool hasFocus,
            float3 focusPos
        )
        {
            if (!_enablePhysicsRaycast || count <= 0)
            {
                _pendingRaycastCount = 0;
                return;
            }

            EnsureRaycastCapacity(count);
            var nearSq = RaycastNearDistanceMeters * RaycastNearDistanceMeters;
            var midSq = RaycastMidDistanceMeters * RaycastMidDistanceMeters;
            var queryParams = new QueryParameters(_physicsLayerMask, false, QueryTriggerInteraction.Ignore, false);
            var probeDist = _volume.VoxelSize * 1.5f;
            var offset = _volume.VoxelSize * 0.35f;

            var queued = 0;
            for (var i = 0; i < count; i++)
            {
                if (surfaceActive[i] == 0)
                {
                    continue;
                }

                var pos = surfacePositions[i];
                if (hasFocus)
                {
                    var dSq = math.distancesq(pos, focusPos);
                    if (dSq > midSq)
                    {
                        continue;
                    }

                    if (dSq > nearSq && ((i + _frameCounter) % RaycastMidIntervalFrames) != 0)
                    {
                        continue;
                    }
                }

                var n = math.normalizesafe(surfaceNormals[i], new float3(0f, 1f, 0f));
                var origin = pos + n * offset;
                _rayCommands[queued] = new RaycastCommand(
                    new Vector3(origin.x, origin.y, origin.z),
                    new Vector3(-n.x, -n.y, -n.z),
                    queryParams,
                    probeDist
                );
                _rayAgentIndices[queued] = i;
                queued++;
            }

            _pendingRaycastCount = queued;
            if (queued > 0)
            {
                _pendingRaycastHandle = RaycastCommand.ScheduleBatch(
                    _rayCommands.GetSubArray(0, queued),
                    _rayHits.GetSubArray(0, queued),
                    32
                );
            }
        }

        public void CopySampleFlowVectorsForOverlay(
            int goalSlot,
            List<(float3 Position, float3 Direction, float3 Normal, float Cost)> destination,
            int stride = 3
        )
        {
            var clampedSlot = math.clamp(goalSlot, 0, SlotCount - 1);
            var step = math.max(1, stride);
            foreach (var kvp in _dynamicChunks)
            {
                var coord = kvp.Key;
                var dyn = kvp.Value;
                if (!_staticChunks.TryGetValue(coord, out var st) || st.Nodes.Length == 0)
                {
                    continue;
                }

                var slotBase = clampedSlot * st.Nodes.Length;
                for (var i = 0; i < st.Nodes.Length; i += step)
                {
                    var dist = dyn.SlotDistances[slotBase + i];
                    if (dist >= BurstSurfaceChunkIntegrateJob.UnreachableDist)
                    {
                        continue;
                    }

                    var node = st.Nodes[i];
                    var air =
                        coord * VoxelGridCoord.ChunkSize + SurfaceFaceMath.UnpackLocalCoord(node.PackedLocalCoord);
                    var n = (float3)SurfaceFaceMath.FaceNormalInt(node.FaceDir);
                    var center = SurfaceFaceMath.ComputeFaceWorldCenter(
                        air,
                        node.FaceDir,
                        _volume.Origin,
                        _volume.VoxelSize
                    );
                    if (
                        TrySampleFlowWith2DHinge(
                            center + n * (_volume.VoxelSize * 0.1f),
                            n,
                            clampedSlot,
                            out var dir,
                            out _,
                            out var estDist,
                            out _
                        )
                        && math.lengthsq(dir) > 1e-4f
                    )
                    {
                        destination.Add((center + n * 0.08f, dir, n, estDist));
                    }
                }
            }
        }

        public void WarmAllStaticChunksForOverlay(CrowdGoalSlotManager goalManager, int maxChunks = 256)
        {
            if (goalManager.ActiveGoalCount == 0 || _staticChunks.Count == 0)
            {
                return;
            }

            var requested = 0;
            foreach (var kvp in _staticChunks)
            {
                if (requested >= maxChunks)
                {
                    break;
                }

                if (kvp.Value.Nodes.Length > 0)
                {
                    RequestChunkActive(kvp.Key);
                    requested++;
                }
            }

            if (requested > 0)
            {
                var passes = math.clamp(requested, 2, 12);
                for (var p = 0; p < passes; p++)
                {
                    UpdateFields(goalManager, chunkRebuildBudget: requested, allowAmortizedDensityRefresh: false);
                }
            }
        }

        public bool TryResolveGoal(
            float3 requestedGoal,
            int snapRadiusCells,
            int maxVerticalSnapCells,
            out float3 resolvedGoal,
            out bool isNearestFallback
        )
        {
            resolvedGoal = requestedGoal;
            isNearestFallback = false;

            var ro = _volume.AsReadOnly();
            var reqVoxel = ro.WorldToVoxel(requestedGoal);
            var hRadius = math.max(0, snapRadiusCells);
            var vRadius = math.max(0, maxVerticalSnapCells);
            var maxDistMeters = math.max(hRadius, vRadius) * _volume.VoxelSize + _volume.VoxelSize;
            var maxDistSq = maxDistMeters * maxDistMeters;

            if (ro.IsVoxelInBounds(reqVoxel))
            {
                var minChunk = VoxelMathUnity.VoxelToChunk(reqVoxel - new int3(hRadius, vRadius, hRadius));
                var maxChunk = VoxelMathUnity.VoxelToChunk(reqVoxel + new int3(hRadius, vRadius, hRadius));
                var bestExactDistSq = float.MaxValue;
                var bestExactPos = float3.zero;
                var foundExact = false;

                for (var cy = minChunk.y; cy <= maxChunk.y; cy++)
                {
                    for (var cz = minChunk.z; cz <= maxChunk.z; cz++)
                    {
                        for (var cx = minChunk.x; cx <= maxChunk.x; cx++)
                        {
                            var cc = new int3(cx, cy, cz);
                            if (!_staticChunks.TryGetValue(cc, out var st) || st.Nodes.Length == 0)
                            {
                                continue;
                            }

                            for (var i = 0; i < st.Nodes.Length; i++)
                            {
                                var node = st.Nodes[i];
                                var air =
                                    cc * VoxelGridCoord.ChunkSize
                                    + SurfaceFaceMath.UnpackLocalCoord(node.PackedLocalCoord);
                                var n = (float3)SurfaceFaceMath.FaceNormalInt(node.FaceDir);
                                var center =
                                    SurfaceFaceMath.ComputeFaceWorldCenter(
                                        air,
                                        node.FaceDir,
                                        _volume.Origin,
                                        _volume.VoxelSize
                                    )
                                    + n * (_volume.VoxelSize * 0.2f);
                                var dSq = math.distancesq(center, requestedGoal);
                                if (dSq <= maxDistSq && dSq < bestExactDistSq)
                                {
                                    bestExactDistSq = dSq;
                                    bestExactPos = center;
                                    foundExact = true;
                                }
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

            var bestFallbackDistSq = float.MaxValue;
            var bestFallbackPos = float3.zero;
            var foundFallback = false;
            foreach (var kvp in _staticChunks)
            {
                var cc = kvp.Key;
                var st = kvp.Value;
                for (var i = 0; i < st.Nodes.Length; i++)
                {
                    var node = st.Nodes[i];
                    var air = cc * VoxelGridCoord.ChunkSize + SurfaceFaceMath.UnpackLocalCoord(node.PackedLocalCoord);
                    var n = (float3)SurfaceFaceMath.FaceNormalInt(node.FaceDir);
                    var center =
                        SurfaceFaceMath.ComputeFaceWorldCenter(air, node.FaceDir, _volume.Origin, _volume.VoxelSize)
                        + n * (_volume.VoxelSize * 0.2f);
                    var dSq = math.distancesq(center, requestedGoal);
                    if (dSq < bestFallbackDistSq)
                    {
                        bestFallbackDistSq = dSq;
                        bestFallbackPos = center;
                        foundFallback = true;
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

        private void ExtractStaticChunk(int3 chunkCoord)
        {
            _extractTargetsScratch.Clear();
            _extractTargetsScratch.Add(chunkCoord);
            ExtractStaticChunksBatchBurst(_extractTargetsScratch.AsArray());
        }

        private void ExtractStaticChunksBatchBurst(NativeArray<int3> targetChunks)
        {
            var count = targetChunks.Length;
            if (count == 0)
            {
                return;
            }

            const int maxFaces = BurstExtractSurfaceChunksBatchJob.MaxFacesPerChunk;
            const int keyTableSize = BurstExtractSurfaceChunksBatchJob.LocalKeyTableSize;

            // Process in capped chunks of 24 so scratch stays bounded in memory while keeping 4-core parallelism saturated
            const int maxBatch = 24;
            var batchTargets = _extractBatchTargetsScratch;
            var offset = 0;
            while (offset < count)
            {
                var batchLen = math.min(maxBatch, count - offset);
                for (var b = 0; b < batchLen; b++)
                {
                    batchTargets[b] = targetChunks[offset + b];
                }

                var neededNodes = batchLen * maxFaces;
                var neededKeys = batchLen * keyTableSize;
                if (_extractNodesScratch.Length < neededNodes)
                {
                    _extractNodesScratch.ResizeUninitialized(neededNodes);
                }

                if (_extractKeyScratch.Length < neededKeys)
                {
                    _extractKeyScratch.ResizeUninitialized(neededKeys);
                }

                if (_extractCountsScratch.Length < batchLen)
                {
                    _extractCountsScratch.ResizeUninitialized(batchLen);
                }

                var job = new BurstExtractSurfaceChunksBatchJob
                {
                    Volume = _volume.AsReadOnly(),
                    TargetChunks = batchTargets.GetSubArray(0, batchLen),
                    Profile = _profile,
                    WallNormalYThreshold = SurfaceWallNormalYThreshold,
                    OutNodes = _extractNodesScratch.AsArray().GetSubArray(0, neededNodes),
                    KeyScratch = _extractKeyScratch.AsArray().GetSubArray(0, neededKeys),
                    OutNodeCounts = _extractCountsScratch.AsArray().GetSubArray(0, batchLen),
                };
                job.Schedule(batchLen, 1).Complete();

                for (var b = 0; b < batchLen; b++)
                {
                    var coord = batchTargets[b];
                    var nodeCount = _extractCountsScratch[b];
                    var nodesArr = new NativeArray<SurfaceFaceNodeStatic>(nodeCount, Allocator.Persistent);
                    if (nodeCount > 0)
                    {
                        NativeArray<SurfaceFaceNodeStatic>.Copy(
                            _extractNodesScratch.AsArray(),
                            b * maxFaces,
                            nodesArr,
                            0,
                            nodeCount
                        );
                    }

                    uint nextVer = 1u;
                    StaticSurfaceChunk entry;
                    if (_staticChunks.TryGetValue(coord, out var oldChunk))
                    {
                        _totalStaticBytes -= oldChunk.StaticBytes;
                        nextVer = oldChunk.Version + 1u;
                        if (oldChunk.Nodes.IsCreated)
                        {
                            oldChunk.Nodes.Dispose();
                        }

                        if (oldChunk.BorderLinks.IsCreated)
                        {
                            oldChunk.BorderLinks.Clear();
                        }
                        else
                        {
                            oldChunk.BorderLinks = new NativeList<SurfaceBorderLink>(16, Allocator.Persistent);
                        }

                        oldChunk.NeighborChunks.Clear();
                        entry = oldChunk;
                    }
                    else
                    {
                        entry = _freeStaticChunks.Count > 0 ? _freeStaticChunks.Pop() : new StaticSurfaceChunk();
                        entry.BorderLinks = new NativeList<SurfaceBorderLink>(16, Allocator.Persistent);
                        entry.NeighborChunks.Clear();
                    }

                    entry.ChunkCoord = coord;
                    entry.Nodes = nodesArr;
                    entry.Version = nextVer;
                    _staticChunks[coord] = entry;
                    _totalStaticBytes += entry.StaticBytes;
                    _dynamicChunks.TryGetValue(coord, out var curDyn);
                    UpdateBurstChunkView(coord, entry, curDyn);
                }

                offset += batchLen;
            }
        }

        private unsafe void UpdateBurstChunkView(int3 chunkCoord, StaticSurfaceChunk st, DynamicSurfaceChunk? dyn)
        {
            if (_burstChunkViews.Count() + 1 >= (int)(_burstChunkViews.Capacity * 0.75f))
            {
                _burstChunkViews.Capacity = math.max(64, _burstChunkViews.Capacity * 2);
            }

            var view = new SurfaceChunkBurstView
            {
                Nodes = st.Nodes.Length > 0 ? (SurfaceFaceNodeStatic*)st.Nodes.GetUnsafeReadOnlyPtr() : null,
                SlotDistances =
                    dyn != null && dyn.SlotDistances.Length > 0 ? (ushort*)dyn.SlotDistances.GetUnsafePtr() : null,
                Density = dyn != null && dyn.Density.Length > 0 ? (byte*)dyn.Density.GetUnsafePtr() : null,
                BorderLinks =
                    st.BorderLinks.IsCreated && st.BorderLinks.Length > 0
                        ? (SurfaceBorderLink*)st.BorderLinks.GetUnsafeReadOnlyPtr()
                        : null,
                NodeCount = st.Nodes.Length,
                BorderLinkCount = st.BorderLinks.IsCreated ? st.BorderLinks.Length : 0,
                HasDynamic = (byte)(dyn != null ? 1 : 0),
                SlotChunkDist0 = GetSlotChunkDist(chunkCoord, 0),
                SlotChunkDist1 = GetSlotChunkDist(chunkCoord, 1),
                SlotChunkDist2 = GetSlotChunkDist(chunkCoord, 2),
                SlotChunkDist3 = GetSlotChunkDist(chunkCoord, 3),
                SlotChunkDist4 = GetSlotChunkDist(chunkCoord, 4),
            };
            _burstChunkViews[chunkCoord] = view;
        }

        private ushort GetSlotChunkDist(int3 chunkCoord, int slot) =>
            _slotChunkDistances[slot].TryGetValue(chunkCoord, out var d)
                ? d
                : BurstSurfaceChunkIntegrateJob.UnreachableDist;

        private void RefreshAllBurstChunkViewSlotDistances(int slotMask)
        {
            foreach (var kvp in _staticChunks)
            {
                var coord = kvp.Key;
                if (_burstChunkViews.TryGetValue(coord, out var view))
                {
                    if ((slotMask & 1) != 0)
                    {
                        view.SlotChunkDist0 = GetSlotChunkDist(coord, 0);
                    }

                    if ((slotMask & 2) != 0)
                    {
                        view.SlotChunkDist1 = GetSlotChunkDist(coord, 1);
                    }

                    if ((slotMask & 4) != 0)
                    {
                        view.SlotChunkDist2 = GetSlotChunkDist(coord, 2);
                    }

                    if ((slotMask & 8) != 0)
                    {
                        view.SlotChunkDist3 = GetSlotChunkDist(coord, 3);
                    }

                    if ((slotMask & 16) != 0)
                    {
                        view.SlotChunkDist4 = GetSlotChunkDist(coord, 4);
                    }

                    _burstChunkViews[coord] = view;
                }
            }
        }

        private void SelectClosestChunksToFront(List<int3> chunks, int topK, CrowdGoalSlotManager goalManager)
        {
            var limit = math.min(topK, chunks.Count);
            for (var i = 0; i < limit; i++)
            {
                var bestIdx = i;
                var bestDist = GetMinChunkActiveDistance(chunks[i], goalManager);
                for (var j = i + 1; j < chunks.Count; j++)
                {
                    var d = GetMinChunkActiveDistance(chunks[j], goalManager);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestIdx = j;
                    }
                }

                if (bestIdx != i)
                {
                    (chunks[i], chunks[bestIdx]) = (chunks[bestIdx], chunks[i]);
                }
            }
        }

        private void SortPrefixChunksByMinDistance(List<int3> chunks, int count, CrowdGoalSlotManager goalManager)
        {
            for (var i = 1; i < count; i++)
            {
                var key = chunks[i];
                var keyDist = GetMinChunkActiveDistance(key, goalManager);
                var j = i - 1;
                while (j >= 0 && GetMinChunkActiveDistance(chunks[j], goalManager) > keyDist)
                {
                    chunks[j + 1] = chunks[j];
                    j--;
                }

                chunks[j + 1] = key;
            }
        }

        private ushort GetMinChunkActiveDistance(int3 coord, CrowdGoalSlotManager goalManager)
        {
            var best = BurstSurfaceChunkIntegrateJob.UnreachableDist;
            for (var s = 0; s < SlotCount; s++)
            {
                if (s > 0 && !goalManager.TryGetSlotGoal(s, out _))
                {
                    continue;
                }

                var d = GetSlotChunkDist(coord, s);
                if (d < best)
                {
                    best = d;
                }
            }

            return best;
        }

        private void InvalidateUpstreamCoarseNeighbors(StaticSurfaceChunk integratedChunk, int slot)
        {
            var distMap = _slotChunkDistances[slot];
            if (!distMap.TryGetValue(integratedChunk.ChunkCoord, out var myDist))
            {
                return;
            }

            var slotBit = (byte)(1 << slot);
            for (var i = 0; i < integratedChunk.NeighborChunks.Length; i++)
            {
                var nbCoord = integratedChunk.NeighborChunks[i];
                if (
                    _dynamicChunks.TryGetValue(nbCoord, out var nbDyn)
                    && (nbDyn.UsedCoarseSeedMask & slotBit) != 0
                    && distMap.TryGetValue(nbCoord, out var nbDist)
                    && nbDist > myDist
                )
                {
                    nbDyn.IntegratedSlotVersions[slot] = 0u;
                    nbDyn.UsedCoarseSeedMask &= (byte)~slotBit;
                }
            }
        }

        private void LinkAllBorderEdges()
        {
            _extractTargetsScratch.Clear();
            foreach (var kvp in _staticChunks)
            {
                _extractTargetsScratch.Add(kvp.Key);
            }

            LinkBorderEdgesBatchBurst(_extractTargetsScratch.AsArray());
        }

        private void LinkBorderEdgesBatchBurst(NativeArray<int3> targetChunks)
        {
            var count = targetChunks.Length;
            if (count == 0)
            {
                return;
            }

            const int maxBorders = BurstLinkSurfaceBordersJob.MaxBordersPerChunk;
            const int maxBatch = 24;
            var batchTargets = new NativeArray<int3>(math.min(count, maxBatch), Allocator.TempJob);
            try
            {
                var offset = 0;
                while (offset < count)
                {
                    var batchLen = math.min(maxBatch, count - offset);
                    for (var b = 0; b < batchLen; b++)
                    {
                        batchTargets[b] = targetChunks[offset + b];
                    }

                    var neededLinks = batchLen * maxBorders;
                    if (_linkBordersScratch.Length < neededLinks)
                    {
                        _linkBordersScratch.ResizeUninitialized(neededLinks);
                    }

                    if (_linkCountsScratch.Length < batchLen)
                    {
                        _linkCountsScratch.ResizeUninitialized(batchLen);
                    }

                    new BurstLinkSurfaceBordersJob
                    {
                        Volume = _volume.AsReadOnly(),
                        TargetChunks = batchTargets.GetSubArray(0, batchLen),
                        ChunkViews = _burstChunkViews.AsReadOnly(),
                        OutBorderLinks = _linkBordersScratch.AsArray().GetSubArray(0, neededLinks),
                        OutBorderCounts = _linkCountsScratch.AsArray().GetSubArray(0, batchLen),
                    }
                        .Schedule(batchLen, 1)
                        .Complete();

                    for (var b = 0; b < batchLen; b++)
                    {
                        var coord = batchTargets[b];
                        if (!_staticChunks.TryGetValue(coord, out var st))
                        {
                            continue;
                        }

                        var linkCount = _linkCountsScratch[b];
                        _totalStaticBytes -= (long)st.BorderLinks.Length * 20L;
                        st.BorderLinks.ResizeUninitialized(linkCount);
                        if (linkCount > 0)
                        {
                            NativeArray<SurfaceBorderLink>.Copy(
                                _linkBordersScratch.AsArray(),
                                b * maxBorders,
                                st.BorderLinks.AsArray(),
                                0,
                                linkCount
                            );
                        }

                        _totalStaticBytes += (long)linkCount * 20L;
                        RebuildUniqueNeighborChunks(st);
                        _dynamicChunks.TryGetValue(coord, out var dyn);
                        UpdateBurstChunkView(coord, st, dyn);
                    }

                    offset += batchLen;
                }
            }
            finally
            {
                batchTargets.Dispose();
            }
        }

        private void LinkBorderEdgesForChunk(StaticSurfaceChunk st)
        {
            _totalStaticBytes -= (long)st.BorderLinks.Length * 20L;
            st.BorderLinks.Clear();

            var ro = _volume.AsReadOnly();
            var origin = st.ChunkCoord * VoxelGridCoord.ChunkSize;

            for (var i = 0; i < st.Nodes.Length; i++)
            {
                var node = st.Nodes[i];
                var local = SurfaceFaceMath.UnpackLocalCoord(node.PackedLocalCoord);
                // Only faces on the chunk shell can cross into neighbor chunks
                if (local.x > 0 && local.x < 15 && local.y > 0 && local.y < 15 && local.z > 0 && local.z < 15)
                {
                    continue;
                }

                var air = origin + local;
                var n = SurfaceFaceMath.FaceNormalInt(node.FaceDir);
                SurfaceFaceMath.GetFaceTangents(node.FaceDir, out var t0, out var t1, out var t2, out var t3);
                var modified = false;

                for (var e = 0; e < 4; e++)
                {
                    var curNb = node.GetNeighbor(e);
                    if (
                        curNb != SurfaceFaceMath.InvalidNeighbor
                        && (curNb & SurfaceFaceMath.CrossChunkNeighborFlag) == 0
                    )
                    {
                        continue;
                    }

                    var t = e == 0 ? t0 : (e == 1 ? t1 : (e == 2 ? t2 : t3));
                    if (
                        TryFindEdgeTarget(
                            in ro,
                            air,
                            n,
                            node.FaceDir,
                            t,
                            out var targetAir,
                            out var targetDir,
                            out var isInner
                        )
                    )
                    {
                        var targetChunk = VoxelMathUnity.VoxelToChunk(targetAir);
                        if (
                            !math.all(targetChunk == st.ChunkCoord)
                            && _staticChunks.TryGetValue(targetChunk, out var nbSt)
                        )
                        {
                            var tLocal = VoxelMathUnity.VoxelToLocal(targetAir);
                            if (
                                nbSt.TryFindFaceIndex(
                                    SurfaceFaceMath.PackLocalFaceKey(tLocal, targetDir),
                                    out var nbLocalFace
                                )
                            )
                            {
                                var borderIdx = st.BorderLinks.Length;
                                if (borderIdx <= SurfaceFaceMath.CrossChunkIndexMask)
                                {
                                    st.BorderLinks.Add(
                                        new SurfaceBorderLink
                                        {
                                            TargetChunk = targetChunk,
                                            SourceLocalFace = (ushort)i,
                                            TargetLocalFace = nbLocalFace,
                                            TargetFaceDir = targetDir,
                                            IsInnerCorner = (byte)(isInner ? 1 : 0),
                                        }
                                    );
                                    node.SetNeighbor(e, (ushort)(SurfaceFaceMath.CrossChunkNeighborFlag | borderIdx));
                                    node.NonConnectedEdgeMask &= (byte)~(1 << e);
                                    modified = true;
                                }
                            }
                        }
                    }
                    else
                    {
                        node.SetNeighbor(e, SurfaceFaceMath.InvalidNeighbor);
                        node.NonConnectedEdgeMask |= (byte)(1 << e);
                        modified = true;
                    }
                }

                if (modified)
                {
                    st.Nodes[i] = node;
                }
            }

            _totalStaticBytes += (long)st.BorderLinks.Length * 20L;
            RebuildUniqueNeighborChunks(st);
        }

        private static void RebuildUniqueNeighborChunks(StaticSurfaceChunk st)
        {
            st.NeighborChunks.Clear();
            for (var i = 0; i < st.BorderLinks.Length; i++)
            {
                var nb = st.BorderLinks[i].TargetChunk;
                var exists = false;
                for (var j = 0; j < st.NeighborChunks.Length; j++)
                {
                    if (math.all(st.NeighborChunks[j] == nb))
                    {
                        exists = true;
                        break;
                    }
                }

                if (!exists && st.NeighborChunks.Length < st.NeighborChunks.Capacity)
                {
                    st.NeighborChunks.Add(nb);
                }
            }
        }

        private static bool TryFindEdgeTarget(
            in VoxelVolumeReadOnly ro,
            int3 air,
            int3 n,
            byte faceDir,
            int3 t,
            out int3 targetAir,
            out byte targetDir,
            out bool isInnerCorner
        )
        {
            var sideAir = air + t;
            if (!ro.IsVoxelInBounds(sideAir))
            {
                targetAir = default;
                targetDir = 0;
                isInnerCorner = false;
                return false;
            }

            // 1. Inner 90-degree corner: neighbor along tangent is solid, turn onto face facing -t in same air voxel
            if (ro.GetCell(sideAir).IsSolid)
            {
                targetAir = air;
                targetDir = SurfaceFaceMath.DirToFaceDir(-t);
                isInnerCorner = true;
                return true;
            }

            // 2. Planar step: sideAir is empty and has solid underneath (sideAir - n)
            var sideSolid = sideAir - n;
            if (ro.IsVoxelInBounds(sideSolid) && ro.GetCell(sideSolid).IsSolid)
            {
                targetAir = sideAir;
                targetDir = faceDir;
                isInnerCorner = false;
                return true;
            }

            // 3. Outer 90-degree wrap: wrap around the supporting solid block (air - n) onto sideAir - n facing +t
            if (ro.IsVoxelInBounds(sideSolid) && ro.GetCell(sideSolid).IsEmpty)
            {
                targetAir = sideSolid;
                targetDir = SurfaceFaceMath.DirToFaceDir(t);
                isInnerCorner = false;
                return true;
            }

            targetAir = default;
            targetDir = 0;
            isInnerCorner = false;
            return false;
        }

        private void ComputeInterChunkDistancesForSlot(int slot, CrowdGoalSlotManager goalManager)
        {
            var distMap = _slotChunkDistances[slot];
            distMap.Clear();
            _chunkDijkstraPqScratch.Clear();
            var pq = _chunkDijkstraPqScratch;
            var ro = _volume.AsReadOnly();

            if (slot == CrowdGoalSlotManager.AllGoalsSlot)
            {
                var goals = goalManager.ActiveGoalsArray;
                for (var i = 0; i < goals.Length; i++)
                {
                    var gc = ResolveGoalSurfaceChunk(in ro, goals[i].Position);
                    distMap[gc] = 0;
                    PushChunkHeap(pq, (gc, 0));
                }
            }
            else if (goalManager.TryGetSlotGoal(slot, out var g))
            {
                var gc = ResolveGoalSurfaceChunk(in ro, g.Position);
                distMap[gc] = 0;
                PushChunkHeap(pq, (gc, 0));
            }

            const int chunkStep = VoxelGridCoord.ChunkSize * BurstSurfaceChunkIntegrateJob.CardinalStepCost;
            while (pq.Count > 0)
            {
                var (cur, curDist) = PopChunkHeap(pq);
                if (distMap.TryGetValue(cur, out var known) && curDist > known)
                {
                    continue;
                }

                if (!_staticChunks.TryGetValue(cur, out var st))
                {
                    continue;
                }

                for (var i = 0; i < st.NeighborChunks.Length; i++)
                {
                    var nbChunk = st.NeighborChunks[i];
                    var cand = curDist + chunkStep;
                    if (cand >= BurstSurfaceChunkIntegrateJob.UnreachableDist)
                    {
                        continue;
                    }

                    if (!distMap.TryGetValue(nbChunk, out var old) || cand < old)
                    {
                        distMap[nbChunk] = (ushort)cand;
                        PushChunkHeap(pq, (nbChunk, (ushort)cand));
                    }
                }
            }
        }

        private unsafe bool TryEnsureDynamicChunk(
            int3 chunkCoord,
            StaticSurfaceChunk st,
            bool pin,
            out DynamicSurfaceChunk? dyn
        )
        {
            if (_dynamicChunks.TryGetValue(chunkCoord, out var existing))
            {
                _lruPool.TryGetAndTouch(chunkCoord, out _);
                if (pin)
                {
                    _lruPool.Pin(chunkCoord);
                }

                dyn = existing;
                return true;
            }

            var faceCount = st.Nodes.Length;
            var expectedBytes = (long)faceCount * SlotCount * 2L + faceCount;
            _evictedScratch.Clear();
            if (!_lruPool.TryTouchOrInsert(chunkCoord, payloadIndex: 0, expectedBytes, pin, _evictedScratch))
            {
                dyn = null;
                return false;
            }

            for (var i = 0; i < _evictedScratch.Count; i++)
            {
                var evKey = _evictedScratch[i].Key;
                if (_dynamicChunks.TryGetValue(evKey, out var evicted))
                {
                    evicted.Dispose();
                    _dynamicChunks.Remove(evKey);
                    _freeDynamicChunks.Push(evicted);
                    if (_staticChunks.TryGetValue(evKey, out var evSt))
                    {
                        UpdateBurstChunkView(evKey, evSt, null);
                    }
                }
            }

            var created = _freeDynamicChunks.Count > 0 ? _freeDynamicChunks.Pop() : new DynamicSurfaceChunk();
            created.ChunkCoord = chunkCoord;
            created.FaceCount = faceCount;
            created.SlotDistances = new NativeArray<ushort>(faceCount * SlotCount, Allocator.Persistent);
            created.Density = new NativeArray<byte>(faceCount, Allocator.Persistent);
            created.HasNonZeroDensity = 0;
            created.UsedCoarseSeedMask = 0;
            Array.Clear(created.IntegratedSlotVersions, 0, SlotCount);
            if (created.SlotDistances.Length > 0)
            {
                UnsafeUtility.MemSet(
                    created.SlotDistances.GetUnsafePtr(),
                    0xFF,
                    (long)created.SlotDistances.Length * sizeof(ushort)
                );
            }

            _dynamicChunks[chunkCoord] = created;
            UpdateBurstChunkView(chunkCoord, st, created);
            dyn = created;
            return true;
        }

        private void BuildSeedsForChunkSlot(
            StaticSurfaceChunk st,
            DynamicSurfaceChunk dyn,
            int slot,
            CrowdGoalSlotManager goalManager
        )
        {
            // 1. Direct goal seeds in this chunk
            if (slot == CrowdGoalSlotManager.AllGoalsSlot)
            {
                var goals = goalManager.ActiveGoalsArray;
                for (var i = 0; i < goals.Length; i++)
                {
                    TryAddGoalSeedToChunk(st, goals[i].Position);
                }
            }
            else if (goalManager.TryGetSlotGoal(slot, out var g))
            {
                TryAddGoalSeedToChunk(st, g.Position);
            }

            // 2. Border seeds imported directly from st.BorderLinks (O(borderLinks) instead of O(nodes * 4))
            var chunkDistMap = _slotChunkDistances[slot];
            if (chunkDistMap.TryGetValue(st.ChunkCoord, out var myChunkDist))
            {
                for (var i = 0; i < st.BorderLinks.Length; i++)
                {
                    var link = st.BorderLinks[i];
                    if (!chunkDistMap.TryGetValue(link.TargetChunk, out var nbChunkDist) || nbChunkDist >= myChunkDist)
                    {
                        continue;
                    }

                    var localFace = link.SourceLocalFace;
                    if (localFace >= st.Nodes.Length)
                    {
                        continue;
                    }

                    var nodeCost = st.Nodes[localFace].BaseCost;
                    var seedDist = (ushort)
                        math.min(BurstSurfaceChunkIntegrateJob.UnreachableDist - 1, nbChunkDist + nodeCost);
                    if (
                        _dynamicChunks.TryGetValue(link.TargetChunk, out var nbDyn)
                        && nbDyn.IntegratedSlotVersions[slot] != 0u
                        && _staticChunks.TryGetValue(link.TargetChunk, out var nbSt)
                        && link.TargetLocalFace < nbSt.Nodes.Length
                    )
                    {
                        _lruPool.Pin(link.TargetChunk);
                        unsafe
                        {
                            var nbDistPtr =
                                (ushort*)nbDyn.SlotDistances.GetUnsafeReadOnlyPtr()
                                + slot * nbSt.Nodes.Length
                                + link.TargetLocalFace;
                            _seedScratch.Add(
                                new SurfaceChunkSeed
                                {
                                    LocalFaceIndex = localFace,
                                    InitialDistance = seedDist,
                                    NeighborDistPtr = nbDistPtr,
                                    NeighborNodeCost = nodeCost,
                                    HasDynamicNeighbor = 1,
                                    IsBorderSeed = 1,
                                }
                            );
                        }
                    }
                    else
                    {
                        _seedScratch.Add(
                            new SurfaceChunkSeed
                            {
                                LocalFaceIndex = localFace,
                                InitialDistance = seedDist,
                                HasDynamicNeighbor = 0,
                                IsBorderSeed = 1,
                            }
                        );
                    }
                }
            }
        }

        private void TryAddGoalSeedToChunk(StaticSurfaceChunk st, float3 goalWorld)
        {
            var ro = _volume.AsReadOnly();
            var goalChunk = ResolveGoalSurfaceChunk(in ro, goalWorld);
            if (!math.all(goalChunk == st.ChunkCoord))
            {
                return;
            }

            if (TryFindClosestFaceInChunk(st, goalWorld, new float3(0f, 1f, 0f), out var faceIdx) && faceIdx >= 0)
            {
                _seedScratch.Add(new SurfaceChunkSeed { LocalFaceIndex = faceIdx, InitialDistance = 0 });
            }
        }

        private int3 ResolveGoalSurfaceChunk(in VoxelVolumeReadOnly ro, float3 goalWorld)
        {
            var gc = VoxelMathUnity.VoxelToChunk(ro.WorldToVoxel(goalWorld));
            if (_staticChunks.TryGetValue(gc, out var st) && st.Nodes.Length > 0)
            {
                return gc;
            }

            var bestChunk = gc;
            var bestDistSq = float.MaxValue;
            foreach (var kvp in _staticChunks)
            {
                if (kvp.Value.Nodes.Length == 0)
                {
                    continue;
                }

                var center =
                    _volume.Origin
                    + ((float3)(kvp.Key * VoxelGridCoord.ChunkSize) + new float3(8f, 8f, 8f)) * _volume.VoxelSize;
                var dSq = math.distancesq(center, goalWorld);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestChunk = kvp.Key;
                }
            }

            return bestChunk;
        }

        private bool TryResolveNeighborInfo(
            StaticSurfaceChunk curSt,
            DynamicSurfaceChunk curDyn,
            int curSlotBase,
            int slot,
            ushort nbRef,
            out ushort nbDist,
            out int3 nbAir,
            out byte nbFaceDir,
            out int nbBaseCost
        )
        {
            if ((nbRef & SurfaceFaceMath.CrossChunkNeighborFlag) == 0)
            {
                var nbNode = curSt.Nodes[nbRef];
                nbDist = curDyn.SlotDistances[curSlotBase + nbRef];
                nbAir =
                    curSt.ChunkCoord * VoxelGridCoord.ChunkSize
                    + SurfaceFaceMath.UnpackLocalCoord(nbNode.PackedLocalCoord);
                nbFaceDir = nbNode.FaceDir;
                nbBaseCost = nbNode.BaseCost;
                return nbDist < BurstSurfaceChunkIntegrateJob.UnreachableDist;
            }

            var link = curSt.BorderLinks[nbRef & SurfaceFaceMath.CrossChunkIndexMask];
            if (!_staticChunks.TryGetValue(link.TargetChunk, out var nbSt) || link.TargetLocalFace >= nbSt.Nodes.Length)
            {
                nbDist = BurstSurfaceChunkIntegrateJob.UnreachableDist;
                nbAir = default;
                nbFaceDir = 0;
                nbBaseCost = 10;
                return false;
            }

            var targetNode = nbSt.Nodes[link.TargetLocalFace];
            nbAir =
                nbSt.ChunkCoord * VoxelGridCoord.ChunkSize
                + SurfaceFaceMath.UnpackLocalCoord(targetNode.PackedLocalCoord);
            nbFaceDir = targetNode.FaceDir;
            nbBaseCost = targetNode.BaseCost;

            if (_dynamicChunks.TryGetValue(link.TargetChunk, out var nbDyn))
            {
                nbDist = nbDyn.SlotDistances[slot * nbSt.Nodes.Length + link.TargetLocalFace];
                return nbDist < BurstSurfaceChunkIntegrateJob.UnreachableDist;
            }

            if (_slotChunkDistances[slot].TryGetValue(link.TargetChunk, out var coarseDist))
            {
                nbDist = coarseDist;
                return nbDist < BurstSurfaceChunkIntegrateJob.UnreachableDist;
            }

            nbDist = BurstSurfaceChunkIntegrateJob.UnreachableDist;
            return false;
        }

        private bool TryFindClosestFace(
            float3 worldPos,
            float3 preferredNormal,
            out int3 chunkCoord,
            out int faceIdx,
            out StaticSurfaceChunk staticChunk
        )
        {
            var ro = _volume.AsReadOnly();
            var voxel = ro.WorldToVoxel(worldPos + preferredNormal * (_volume.VoxelSize * 0.2f));
            chunkCoord = VoxelMathUnity.VoxelToChunk(voxel);
            if (_staticChunks.TryGetValue(chunkCoord, out var st) && st.Nodes.Length > 0)
            {
                var local = VoxelMathUnity.VoxelToLocal(voxel);
                var prefDir = SurfaceFaceMath.DirToFaceDir((int3)math.round(preferredNormal));
                if (st.TryFindFaceIndex(SurfaceFaceMath.PackLocalFaceKey(local, prefDir), out var exact))
                {
                    faceIdx = exact;
                    staticChunk = st;
                    return true;
                }

                if (TryFindClosestFaceInChunk(st, worldPos, preferredNormal, out var nearest))
                {
                    faceIdx = nearest;
                    staticChunk = st;
                    return true;
                }
            }

            faceIdx = -1;
            staticChunk = null!;
            return false;
        }

        private bool TryFindClosestFaceInChunk(
            StaticSurfaceChunk st,
            float3 worldPos,
            float3 preferredNormal,
            out int faceIdx
        )
        {
            var ro = _volume.AsReadOnly();
            var baseVoxel = ro.WorldToVoxel(worldPos);
            var origin = st.ChunkCoord * VoxelGridCoord.ChunkSize;
            var bestIdx = -1;
            var bestScore = float.MaxValue;

            for (var dz = -2; dz <= 2; dz++)
            {
                for (var dy = -2; dy <= 2; dy++)
                {
                    for (var dx = -2; dx <= 2; dx++)
                    {
                        var v = baseVoxel + new int3(dx, dy, dz);
                        var local = v - origin;
                        if (
                            (uint)local.x >= VoxelGridCoord.ChunkSize
                            || (uint)local.y >= VoxelGridCoord.ChunkSize
                            || (uint)local.z >= VoxelGridCoord.ChunkSize
                        )
                        {
                            continue;
                        }

                        for (byte f = 0; f < SurfaceFaceMath.FaceDirCount; f++)
                        {
                            if (!st.TryFindFaceIndex(SurfaceFaceMath.PackLocalFaceKey(local, f), out var idx))
                            {
                                continue;
                            }

                            var center = SurfaceFaceMath.ComputeFaceWorldCenter(
                                v,
                                f,
                                _volume.Origin,
                                _volume.VoxelSize
                            );
                            var dSq = math.distancesq(worldPos, center);
                            var nDot = math.dot((float3)SurfaceFaceMath.FaceNormalInt(f), preferredNormal);
                            var score = dSq + (1f - nDot) * 0.25f;
                            if (score < bestScore)
                            {
                                bestScore = score;
                                bestIdx = idx;
                            }
                        }
                    }
                }
            }

            faceIdx = bestIdx;
            return bestIdx >= 0;
        }

        private bool TryResnapLiveVoxelFace(
            in VoxelVolumeReadOnly ro,
            float3 worldPos,
            out float3 snappedPos,
            out float3 snappedNormal
        )
        {
            var seedVoxel = ro.WorldToVoxel(worldPos);
            var maxDistSq =
                FootholdResnapRadiusVoxels * FootholdResnapRadiusVoxels * _volume.VoxelSize * _volume.VoxelSize;
            var bestDistSq = maxDistSq;
            var found = false;
            snappedPos = worldPos;
            snappedNormal = new float3(0f, 1f, 0f);

            for (var dz = -2; dz <= 2; dz++)
            {
                for (var dy = -2; dy <= 2; dy++)
                {
                    for (var dx = -2; dx <= 2; dx++)
                    {
                        var air = seedVoxel + new int3(dx, dy, dz);
                        if (!ro.IsVoxelInBounds(air) || !ro.GetCell(air).IsEmpty)
                        {
                            continue;
                        }

                        for (byte f = 0; f < SurfaceFaceMath.FaceDirCount; f++)
                        {
                            var nInt = SurfaceFaceMath.FaceNormalInt(f);
                            var solid = air - nInt;
                            if (!ro.IsVoxelInBounds(solid) || !ro.GetCell(solid).IsSolid)
                            {
                                continue;
                            }

                            var center = SurfaceFaceMath.ComputeFaceWorldCenter(
                                air,
                                f,
                                _volume.Origin,
                                _volume.VoxelSize
                            );
                            var dSq = math.distancesq(worldPos, center);
                            if (dSq < bestDistSq)
                            {
                                bestDistSq = dSq;
                                snappedPos = center;
                                snappedNormal = (float3)nInt;
                                found = true;
                            }
                        }
                    }
                }
            }

            return found;
        }

        private void EnsureRaycastCapacity(int required)
        {
            if (required <= _rayCommands.Length)
            {
                return;
            }

            _pendingRaycastHandle.Complete();
            var newCap = math.max(required, _rayCommands.Length * 2);
            _rayCommands.Dispose();
            _rayHits.Dispose();
            _rayAgentIndices.Dispose();
            _rayCommands = new NativeArray<RaycastCommand>(newCap, Allocator.Persistent);
            _rayHits = new NativeArray<RaycastHit>(newCap, Allocator.Persistent);
            _rayAgentIndices = new NativeArray<int>(newCap, Allocator.Persistent);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint HashVersion(uint a, uint b, uint c) => a * 73856093u ^ b * 19349663u ^ c * 83492791u;

        private static void PushChunkHeap(List<(int3 Chunk, ushort Dist)> heap, (int3 Chunk, ushort Dist) item)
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

        private static (int3 Chunk, ushort Dist) PopChunkHeap(List<(int3 Chunk, ushort Dist)> heap)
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
            if (_pendingRaycastCount > 0)
            {
                _pendingRaycastHandle.Complete();
                _pendingRaycastCount = 0;
            }

            foreach (var kvp in _staticChunks)
            {
                kvp.Value.Dispose();
            }

            _staticChunks.Clear();
            foreach (var kvp in _dynamicChunks)
            {
                kvp.Value.Dispose();
            }

            _dynamicChunks.Clear();
            _lruPool.Clear();
            if (_batchTasksScratch.IsCreated)
            {
                _batchTasksScratch.Dispose();
            }

            if (_batchUsedCoarseScratch.IsCreated)
            {
                _batchUsedCoarseScratch.Dispose();
            }

            if (_seedScratch.IsCreated)
            {
                _seedScratch.Dispose();
            }

            if (_rayCommands.IsCreated)
            {
                _rayCommands.Dispose();
            }

            if (_rayHits.IsCreated)
            {
                _rayHits.Dispose();
            }

            if (_rayAgentIndices.IsCreated)
            {
                _rayAgentIndices.Dispose();
            }

            if (_burstChunkViews.IsCreated)
            {
                _burstChunkViews.Dispose();
            }

            if (_extractTargetsScratch.IsCreated)
            {
                _extractTargetsScratch.Dispose();
            }

            if (_extractBatchTargetsScratch.IsCreated)
            {
                _extractBatchTargetsScratch.Dispose();
            }

            if (_extractNodesScratch.IsCreated)
            {
                _extractNodesScratch.Dispose();
            }

            if (_extractKeyScratch.IsCreated)
            {
                _extractKeyScratch.Dispose();
            }

            if (_extractCountsScratch.IsCreated)
            {
                _extractCountsScratch.Dispose();
            }

            if (_linkBordersScratch.IsCreated)
            {
                _linkBordersScratch.Dispose();
            }

            if (_linkCountsScratch.IsCreated)
            {
                _linkCountsScratch.Dispose();
            }
        }
    }
}
