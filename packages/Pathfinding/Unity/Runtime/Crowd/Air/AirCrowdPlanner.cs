using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.Crowd.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Crowd.Air
{
    internal sealed class AirCrowdPlanner : IDisposable
    {
        public const int SectorSizeVoxels = 16;
        public const float SectorHysteresisMeters = 4.0f;
        public const float SectorCacheTtlSeconds = 2.0f;
        public const float FailureReplanCooldownSeconds = 0.50f;
        public const float PartialReplanCooldownSeconds = 0.50f;
        public const float PartialStallBackoffSeconds = 2.00f;
        public const int PartialStallThresholdCount = 3;
        public const float GoalMoveInvalidateMeters = 4.0f;
        public const float WaypointReachRadiusMeters = 1.5f;

        private const int MaxTtlOnlyQueriesPerFrame = 4;

        private struct SectorPathCacheEntry
        {
            public FixedList512Bytes<float3> Waypoints;
            public float ExpireTime;
            public float3 GoalWorld;
            public uint WorldVersion;
            public byte IsPartial;
            public byte Valid;
            public byte IsFailure;
        }

        private readonly VoxelVolumeData _volume;
        private readonly AgentProfile _profile;
        private readonly CrowdScratchPool _scratchPool;
        private readonly int _maxExpandedNodes;
        private readonly int3 _gridDims;
        private readonly int _gridCount;

        private NativeArray<int> _chunkGrid;
        private NativeArray<int> _chunkDynBases;
        private NativeList<AirSvoChunkData> _svoChunks;
        private NativeList<ulong> _level1Masks;
        private NativeList<int3> _rebuildCoordsScratch;
        private NativeList<int> _rebuildIndicesScratch;

        private NativeList<AirPathQuery> _pendingQueries;
        private NativeList<AirPathResult> _queryResults;
        private readonly List<(AirSectorKey Key, float3 GoalWorld)> _pendingQueryKeys = new(32);

        private NativeList<AirConfinementEscapeRequest> _escapeRequests;
        private NativeList<AirConfinementEscapeResult> _escapeResults;

        private readonly Dictionary<AirSectorKey, SectorPathCacheEntry> _sectorCache = new(1024);
        private readonly HashSet<AirSectorKey> _queuedSectorKeys = new(64);

        private float _elapsedTime;
        private ushort _searchStamp = 1;
        private int _queriesExecutedThisFrame;
        private int _escapesExecutedThisFrame;
        private bool _disposed;

        public int QueriesExecutedThisFrame => _queriesExecutedThisFrame;
        public int EscapesExecutedThisFrame => _escapesExecutedThisFrame;
        public int CachedSectorPathCount => _sectorCache.Count;
        public AgentProfile Profile => _profile;

        public long TotalMemoryBytes
        {
            get
            {
                long bytes = 0L;
                if (_chunkGrid.IsCreated)
                {
                    bytes += (long)_chunkGrid.Length * 4L;
                }

                if (_chunkDynBases.IsCreated)
                {
                    bytes += (long)_chunkDynBases.Length * 4L;
                }

                if (_svoChunks.IsCreated)
                {
                    bytes += (long)_svoChunks.Capacity * UnsafeUtility.SizeOf<AirSvoChunkData>();
                }

                if (_level1Masks.IsCreated)
                {
                    bytes += (long)_level1Masks.Capacity * 8L;
                }

                bytes += (long)_sectorCache.Count * 560L;
                return bytes;
            }
        }

        public AirCrowdPlanner(
            VoxelVolumeData volume,
            in AgentProfile profile,
            CrowdScratchPool scratchPool,
            int maxExpandedNodes = CrowdWorldSettings.DefaultAirMaxExpandedNodes
        )
        {
            _volume = volume ?? throw new ArgumentNullException(nameof(volume));
            _profile = profile;
            _scratchPool = scratchPool ?? throw new ArgumentNullException(nameof(scratchPool));
            _maxExpandedNodes = math.clamp(maxExpandedNodes, 128, 8192);

            _gridDims = _volume.MaxChunk - _volume.MinChunk + new int3(1);
            _gridCount = _gridDims.x * _gridDims.y * _gridDims.z;

            _chunkGrid = new NativeArray<int>(_gridCount, Allocator.Persistent);
            _chunkDynBases = new NativeArray<int>(_gridCount, Allocator.Persistent);
            for (var i = 0; i < _gridCount; i++)
            {
                _chunkGrid[i] = -1;
                _chunkDynBases[i] = ChunkSlot.UniformAirIndex;
            }

            _svoChunks = new NativeList<AirSvoChunkData>(256, Allocator.Persistent);
            _level1Masks = new NativeList<ulong>(256 * 16, Allocator.Persistent);
            _rebuildCoordsScratch = new NativeList<int3>(64, Allocator.Persistent);
            _rebuildIndicesScratch = new NativeList<int>(64, Allocator.Persistent);
            _pendingQueries = new NativeList<AirPathQuery>(AirSvoMath.MaxParallelQueriesPerBatch, Allocator.Persistent);
            _queryResults = new NativeList<AirPathResult>(AirSvoMath.MaxParallelQueriesPerBatch, Allocator.Persistent);
            _escapeRequests = new NativeList<AirConfinementEscapeRequest>(32, Allocator.Persistent);
            _escapeResults = new NativeList<AirConfinementEscapeResult>(32, Allocator.Persistent);
        }

        public void BuildInitialAllChunks()
        {
            var keys = _volume.ChunkMap.GetKeyArray(Allocator.Temp);
            try
            {
                RebuildForChunks(keys);
            }
            finally
            {
                keys.Dispose();
            }
        }

        public void RebuildForChunks(NativeArray<int3> dirtyChunks)
        {
            if (dirtyChunks.Length == 0)
            {
                return;
            }

            _rebuildCoordsScratch.Clear();
            _rebuildIndicesScratch.Clear();

            for (var i = 0; i < dirtyChunks.Length; i++)
            {
                var coord = dirtyChunks[i];
                if (!_volume.IsChunkInBounds(coord))
                {
                    continue;
                }

                var flat = ChunkToFlatIndex(coord);
                var dynBase = ChunkSlot.UniformAirIndex;
                if (_volume.ChunkMap.TryGetValue(coord, out var slot))
                {
                    dynBase =
                        slot.DynamicDataIndex >= 0
                            ? slot.DynamicDataIndex * VoxelGridCoord.VoxelsPerChunk
                            : slot.DynamicDataIndex;
                }

                _chunkDynBases[flat] = dynBase;

                // Uniform air chunks need no SVO payload slot
                if (dynBase == ChunkSlot.UniformAirIndex)
                {
                    _chunkGrid[flat] = -1;
                    continue;
                }

                var svoIdx = _chunkGrid[flat];
                if (svoIdx < 0)
                {
                    svoIdx = _svoChunks.Length;
                    _svoChunks.Add(default);
                    var oldMaskLen = _level1Masks.Length;
                    _level1Masks.ResizeUninitialized(oldMaskLen + 16);
                    _chunkGrid[flat] = svoIdx;
                }

                _rebuildCoordsScratch.Add(coord);
                _rebuildIndicesScratch.Add(svoIdx);
            }

            if (_rebuildCoordsScratch.Length > 0)
            {
                var job = new BurstBuildAirSvoJob
                {
                    Volume = _volume.AsReadOnly(),
                    TargetChunks = _rebuildCoordsScratch.AsArray(),
                    TargetSvoIndices = _rebuildIndicesScratch.AsArray(),
                    SvoChunks = _svoChunks.AsArray(),
                    Level1Masks = _level1Masks.AsArray(),
                };
                job.Schedule(_rebuildCoordsScratch.Length, 4).Complete();
            }

            // Invalidate sector paths when terrain topology changes
            _sectorCache.Clear();
        }

        public void BeginFrame(float deltaTime)
        {
            _elapsedTime += math.max(0f, deltaTime);
            _queriesExecutedThisFrame = 0;
            _escapesExecutedThisFrame = 0;
            _pendingQueries.Clear();
            _pendingQueryKeys.Clear();
            _queuedSectorKeys.Clear();
            _escapeRequests.Clear();
        }

        public bool IsAirPositionConfined(float3 worldPos, byte reqClearance)
        {
            var ro = _volume.AsReadOnly();
            var v = ro.WorldToVoxel(worldPos);
            if (!ro.IsVoxelInBounds(v))
            {
                return true;
            }

            var cell = ro.GetCell(v);
            return !cell.IsEmpty || cell.Clearance < reqClearance || !_profile.AllowsArea(cell.AreaId);
        }

        public void QueueConfinementEscape(int agentIndex, float3 worldPos, byte reqClearance)
        {
            var v = _volume.AsReadOnly().WorldToVoxel(worldPos);
            _escapeRequests.Add(
                new AirConfinementEscapeRequest
                {
                    AgentIndex = agentIndex,
                    StartVoxel = v,
                    ReqClearance = reqClearance,
                }
            );
        }

        public JobHandle ScheduleQueuedConfinementEscapes(
            JobHandle dependency,
            out NativeArray<AirConfinementEscapeResult> results
        )
        {
            if (_escapeRequests.Length == 0)
            {
                _escapeResults.Clear();
                results = _escapeResults.AsArray();
                return dependency;
            }

            _escapeResults.ResizeUninitialized(_escapeRequests.Length);
            _escapesExecutedThisFrame = _escapeRequests.Length;
            results = _escapeResults.AsArray();
            var job = new BurstAirConfinementEscapeJob
            {
                Volume = _volume.AsReadOnly(),
                Requests = _escapeRequests.AsArray(),
                Profile = _profile,
                Results = results,
            };
            return job.Schedule(_escapeRequests.Length, 1, dependency);
        }

        public NativeArray<AirConfinementEscapeResult> ExecuteQueuedConfinementEscapes()
        {
            ScheduleQueuedConfinementEscapes(default, out var results).Complete();
            return results;
        }

        // Evaluates Terminal Direct-LOS, Sector Path Sharing, or queues an amortized SVO A* query.
        public bool TryComputeDesiredDirection(
            float3 agentPos,
            float3 goalWorld,
            int goalSlot,
            byte reqClearance,
            ref AirAgentPathState state,
            float deltaTime,
            int maxQueriesThisFrame,
            out float3 desiredDir,
            out float distanceToGoal,
            out bool waitingForPath,
            bool skipDirectLosCheck = false
        )
        {
            desiredDir = float3.zero;
            waitingForPath = false;
            var toGoal = goalWorld - agentPos;
            distanceToGoal = math.length(toGoal);

            if (distanceToGoal <= 1e-3f)
            {
                return true;
            }

            var ro = _volume.AsReadOnly();
            var startVoxel = ro.WorldToVoxel(agentPos);
            var goalVoxel = ro.WorldToVoxel(goalWorld);
            var prefVoxels = (int)math.ceil(_profile.PreferredWallClearance * _volume.InvVoxelSize);

            // Terminal direct-LOS tracking layer: bypasses cached polyline whenever safe uniform LOS exists
            if (!skipDirectLosCheck && CheckQuickDirectSafeLos(in ro, startVoxel, goalVoxel, reqClearance, prefVoxels))
            {
                desiredDir = toGoal / distanceToGoal;
                state.PartialStallCount = 0;
                return true;
            }

            // Sector hysteresis: only switch sector once agent moves >= 4m inside the new 16-voxel sector
            var rawSector = VoxelToSector(startVoxel);
            if (state.HasSector == 0)
            {
                state.CurrentSector = rawSector;
                state.HasSector = 1;
            }
            else if (!math.all(rawSector == state.CurrentSector))
            {
                var oldCenter = SectorCenterWorld(state.CurrentSector);
                var halfExtent = SectorSizeVoxels * 0.5f * _volume.VoxelSize + SectorHysteresisMeters;
                var d = math.abs(agentPos - oldCenter);
                if (d.x > halfExtent || d.y > halfExtent || d.z > halfExtent)
                {
                    state.CurrentSector = rawSector;
                    state.WaypointIndex = 0;
                }
            }

            state.ReplanCooldown = math.max(0f, state.ReplanCooldown - deltaTime);
            var sectorKey = new AirSectorKey(state.CurrentSector, goalSlot, reqClearance);
            var goalMoveSq = GoalMoveInvalidateMeters * GoalMoveInvalidateMeters;
            var goalMoved = math.distancesq(state.LastPlannedGoalPos, goalWorld) >= goalMoveSq;
            var terrainDirty = state.LastWorldVersion != _volume.WorldVersion;

            var hasEntry = _sectorCache.TryGetValue(sectorKey, out var cached);
            var cacheVersionMatch = hasEntry && cached.WorldVersion == _volume.WorldVersion;
            var cacheGoalMoved = hasEntry && math.distancesq(cached.GoalWorld, goalWorld) >= goalMoveSq;

            // Failure key suppression (min 0.5s cooldown; invalidated immediately on terrain version change or >=4m goal move)
            var failureSuppressed =
                hasEntry
                && cached.IsFailure != 0
                && _elapsedTime < cached.ExpireTime
                && cacheVersionMatch
                && !cacheGoalMoved;

            if (failureSuppressed)
            {
                waitingForPath = true;
                return false;
            }

            var hasValidCache = hasEntry && cached.Valid != 0;
            var isTtlOnlyExpiry =
                hasValidCache && _elapsedTime >= cached.ExpireTime && cacheVersionMatch && !cacheGoalMoved;
            var cacheExpired =
                !hasValidCache || _elapsedTime >= cached.ExpireTime || !cacheVersionMatch || cacheGoalMoved;

            if (cacheExpired && (state.ReplanCooldown <= 0f || goalMoved || terrainDirty))
            {
                var effectiveBudget = isTtlOnlyExpiry
                    ? math.min(maxQueriesThisFrame, MaxTtlOnlyQueriesPerFrame)
                    : maxQueriesThisFrame;
                TryQueueSectorQuery(sectorKey, startVoxel, goalVoxel, goalWorld, reqClearance, effectiveBudget);
                state.LastPlannedGoalPos = goalWorld;
                state.LastWorldVersion = _volume.WorldVersion;
            }

            if (hasValidCache && !cacheExpired && cached.Waypoints.Length > 0)
            {
                if (state.WaypointIndex >= cached.Waypoints.Length)
                {
                    state.WaypointIndex = cached.Waypoints.Length - 1;
                }

                // Advance along cached polyline
                var wp = cached.Waypoints[state.WaypointIndex];
                if (
                    state.WaypointIndex < cached.Waypoints.Length - 1
                    && math.distancesq(agentPos, wp) <= WaypointReachRadiusMeters * WaypointReachRadiusMeters
                )
                {
                    state.WaypointIndex++;
                    wp = cached.Waypoints[state.WaypointIndex];
                }

                var toWp = wp - agentPos;
                var wpLenSq = math.lengthsq(toWp);
                if (wpLenSq > 1e-4f)
                {
                    desiredDir = toWp * math.rsqrt(wpLenSq);
                }
                else if (cached.IsPartial != 0)
                {
                    // Partial-path endpoint reached: track progress and apply stall backoff if repeated zero progress
                    var curDistSq = math.distancesq(agentPos, goalWorld);
                    if (state.LastProgressDistSq > 0f && curDistSq >= state.LastProgressDistSq - 1.0f)
                    {
                        state.PartialStallCount = (byte)math.min(255, state.PartialStallCount + 1);
                    }
                    else
                    {
                        state.PartialStallCount = 0;
                    }

                    state.LastProgressDistSq = curDistSq;
                    state.ReplanCooldown =
                        state.PartialStallCount >= PartialStallThresholdCount
                            ? PartialStallBackoffSeconds
                            : PartialReplanCooldownSeconds;
                    desiredDir = toGoal / distanceToGoal;
                }

                return math.lengthsq(desiredDir) > 1e-4f;
            }

            waitingForPath = true;
            return false;
        }

        public bool HasPendingQueries => _pendingQueries.Length > 0;

        public JobHandle ScheduleQueuedQueries(JobHandle dependency = default)
        {
            var count = _pendingQueries.Length;
            if (count == 0)
            {
                return dependency;
            }

            _queryResults.ResizeUninitialized(count);
            if (++_searchStamp == 0)
            {
                _searchStamp = 1;
            }

            var job = new BurstAirSvoAStarJob
            {
                Volume = _volume.AsReadOnly(),
                SvoChunks = _svoChunks.AsArray(),
                Level1Masks = _level1Masks.AsArray(),
                ChunkGrid = _chunkGrid,
                ChunkDynBases = _chunkDynBases,
                GridDims = _gridDims,
                Queries = _pendingQueries.AsArray(),
                Profile = _profile,
                MaxExpandedNodes = _maxExpandedNodes,
                Stamp = _searchStamp,
                ScratchPoolRaw = _scratchPool.AirBuffer,
                Results = _queryResults.AsArray(),
            };
            return job.Schedule(count, 1, dependency);
        }

        internal void PrewarmBurst()
        {
            var q = new NativeArray<AirPathQuery>(1, Allocator.TempJob);
            var r = new NativeArray<AirPathResult>(1, Allocator.TempJob);
            try
            {
                q[0] = new AirPathQuery
                {
                    StartVoxel = int3.zero,
                    GoalVoxel = int3.zero,
                    ReqClearance = 1,
                };
                new BurstAirSvoAStarJob
                {
                    Volume = _volume.AsReadOnly(),
                    SvoChunks = _svoChunks.AsArray(),
                    Level1Masks = _level1Masks.AsArray(),
                    ChunkGrid = _chunkGrid,
                    ChunkDynBases = _chunkDynBases,
                    GridDims = _gridDims,
                    Queries = q,
                    Profile = _profile,
                    MaxExpandedNodes = 16,
                    Stamp = 1,
                    ScratchPoolRaw = _scratchPool.AirBuffer,
                    Results = r,
                }
                    .Schedule(1, 1)
                    .Complete();
            }
            finally
            {
                q.Dispose();
                r.Dispose();
            }
        }

        public void CommitCompletedQueries()
        {
            var count = _pendingQueries.Length;
            if (count == 0)
            {
                return;
            }

            _queriesExecutedThisFrame = count;

            for (var i = 0; i < count; i++)
            {
                var (key, goalWorld) = _pendingQueryKeys[i];
                var res = _queryResults[i];
                var succeeded = res.Waypoints.Length > 0;
                var ttlSeconds = succeeded ? SectorCacheTtlSeconds : FailureReplanCooldownSeconds;

                _sectorCache[key] = new SectorPathCacheEntry
                {
                    Waypoints = res.Waypoints,
                    ExpireTime = _elapsedTime + ttlSeconds,
                    GoalWorld = goalWorld,
                    WorldVersion = _volume.WorldVersion,
                    IsPartial = res.IsPartial,
                    Valid = (byte)(succeeded ? 1 : 0),
                    IsFailure = (byte)(succeeded ? 0 : 1),
                };
            }
        }

        public void ExecuteQueuedQueries()
        {
            if (_pendingQueries.Length == 0)
            {
                return;
            }

            ScheduleQueuedQueries().Complete();
            CommitCompletedQueries();
        }

        public bool TryQueryImmediateWaypoints(
            float3 startWorld,
            float3 goalWorld,
            byte reqClearance,
            List<float3> destination,
            out int expandedNodes
        )
        {
            destination.Clear();
            var ro = _volume.AsReadOnly();
            var queries = new NativeArray<AirPathQuery>(1, Allocator.TempJob);
            var results = new NativeArray<AirPathResult>(1, Allocator.TempJob);
            try
            {
                queries[0] = new AirPathQuery
                {
                    StartVoxel = ro.WorldToVoxel(startWorld),
                    GoalVoxel = ro.WorldToVoxel(goalWorld),
                    ReqClearance = reqClearance,
                    ScratchSlotIndex = 0,
                };
                if (++_searchStamp == 0)
                {
                    _searchStamp = 1;
                }

                new BurstAirSvoAStarJob
                {
                    Volume = ro,
                    SvoChunks = _svoChunks.AsArray(),
                    Level1Masks = _level1Masks.AsArray(),
                    ChunkGrid = _chunkGrid,
                    ChunkDynBases = _chunkDynBases,
                    GridDims = _gridDims,
                    Queries = queries,
                    Profile = _profile,
                    MaxExpandedNodes = _maxExpandedNodes,
                    Stamp = _searchStamp,
                    ScratchPoolRaw = _scratchPool.AirBuffer,
                    Results = results,
                }
                    .Schedule(1, 1)
                    .Complete();

                var res = results[0];
                expandedNodes = res.ExpandedNodes;
                for (var i = 0; i < res.Waypoints.Length; i++)
                {
                    destination.Add(res.Waypoints[i]);
                }

                return res.Found != 0;
            }
            finally
            {
                queries.Dispose();
                results.Dispose();
            }
        }

        public void CopyCachedSectorPathsForOverlay(List<List<float3>> destination, int maxPaths = 12)
        {
            var added = 0;
            foreach (var kvp in _sectorCache)
            {
                if (added >= maxPaths)
                {
                    break;
                }

                var entry = kvp.Value;
                if (entry.Valid == 0 || entry.Waypoints.Length == 0)
                {
                    continue;
                }

                var poly = new List<float3>(entry.Waypoints.Length + 1) { SectorCenterWorld(kvp.Key.SectorCoord) };
                for (var i = 0; i < entry.Waypoints.Length; i++)
                {
                    poly.Add(entry.Waypoints[i]);
                }

                destination.Add(poly);
                added++;
            }
        }

        private void TryQueueSectorQuery(
            AirSectorKey key,
            int3 startVoxel,
            int3 goalVoxel,
            float3 goalWorld,
            byte reqClearance,
            int maxQueriesThisFrame
        )
        {
            var cap = math.min(AirSvoMath.MaxParallelQueriesPerBatch, math.max(1, maxQueriesThisFrame));
            if (_pendingQueries.Length >= cap || !_queuedSectorKeys.Add(key))
            {
                return;
            }

            var slotIdx = _pendingQueries.Length;
            _pendingQueries.Add(
                new AirPathQuery
                {
                    StartVoxel = startVoxel,
                    GoalVoxel = goalVoxel,
                    ReqClearance = reqClearance,
                    ScratchSlotIndex = slotIdx,
                }
            );
            _pendingQueryKeys.Add((key, goalWorld));
        }

        private bool CheckQuickDirectSafeLos(in VoxelVolumeReadOnly ro, int3 a, int3 b, byte reqClear, int prefVoxels)
        {
            var diff = b - a;
            var steps = math.max(math.abs(diff.x), math.max(math.abs(diff.y), math.abs(diff.z)));
            if (steps <= 1)
            {
                return true;
            }

            // Cap per-agent quick LOS range to keep steady steering O(1) on long occluded queries
            if (steps > 96)
            {
                return false;
            }

            var startCell = ro.GetCell(a);
            var refArea = startCell.AreaId;
            var reqMin = (byte)math.max(reqClear, prefVoxels);
            var fa = (float3)a + 0.5f;
            var fb = (float3)b + 0.5f;
            var stepVec = (fb - fa) / steps;
            var s = 1;
            while (s <= steps)
            {
                var p = fa + stepVec * s;
                var v = (int3)math.floor(p);
                var c = VoxelMathUnity.VoxelToChunk(v);
                if (!ro.IsChunkInBounds(c))
                {
                    return false;
                }

                var flat = ChunkToFlatIndex(c);
                var dynBase = _chunkDynBases[flat];
                if (dynBase == ChunkSlot.UniformAirIndex && refArea == 0)
                {
                    // Skip entire uniform-air chunk in one step
                    var bMin = (float3)(c * VoxelGridCoord.ChunkSize);
                    var bMax = bMin + new float3(VoxelGridCoord.ChunkSize);
                    var tx =
                        stepVec.x > 1e-5f
                            ? (bMax.x - p.x) / stepVec.x
                            : (stepVec.x < -1e-5f ? (bMin.x - p.x) / stepVec.x : 1e6f);
                    var ty =
                        stepVec.y > 1e-5f
                            ? (bMax.y - p.y) / stepVec.y
                            : (stepVec.y < -1e-5f ? (bMin.y - p.y) / stepVec.y : 1e6f);
                    var tz =
                        stepVec.z > 1e-5f
                            ? (bMax.z - p.z) / stepVec.z
                            : (stepVec.z < -1e-5f ? (bMin.z - p.z) / stepVec.z : 1e6f);
                    s += math.max(1, (int)math.floor(math.min(tx, math.min(ty, tz))));
                    continue;
                }

                var cell = ro.GetCell(v);
                if (
                    !cell.IsEmpty
                    || cell.Clearance < reqMin
                    || cell.AreaId != refArea
                    || !_profile.AllowsArea(cell.AreaId)
                )
                {
                    return false;
                }

                s++;
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int ChunkToFlatIndex(int3 chunk)
        {
            var rel = chunk - _volume.MinChunk;
            return rel.x + rel.y * _gridDims.x + rel.z * _gridDims.x * _gridDims.y;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int3 VoxelToSector(int3 v) => new(v.x >> 4, v.y >> 4, v.z >> 4);

        private float3 SectorCenterWorld(int3 sector) =>
            _volume.Origin
            + ((float3)(sector * SectorSizeVoxels) + new float3(SectorSizeVoxels * 0.5f)) * _volume.VoxelSize;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_chunkGrid.IsCreated)
            {
                _chunkGrid.Dispose();
            }

            if (_chunkDynBases.IsCreated)
            {
                _chunkDynBases.Dispose();
            }

            if (_svoChunks.IsCreated)
            {
                _svoChunks.Dispose();
            }

            if (_level1Masks.IsCreated)
            {
                _level1Masks.Dispose();
            }

            if (_rebuildCoordsScratch.IsCreated)
            {
                _rebuildCoordsScratch.Dispose();
            }

            if (_rebuildIndicesScratch.IsCreated)
            {
                _rebuildIndicesScratch.Dispose();
            }

            if (_pendingQueries.IsCreated)
            {
                _pendingQueries.Dispose();
            }

            if (_queryResults.IsCreated)
            {
                _queryResults.Dispose();
            }

            if (_escapeRequests.IsCreated)
            {
                _escapeRequests.Dispose();
            }

            if (_escapeResults.IsCreated)
            {
                _escapeResults.Dispose();
            }

            _sectorCache.Clear();
        }
    }
}
