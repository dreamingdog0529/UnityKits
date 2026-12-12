using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.AStar
{
    public sealed class PathfindingWorld : IPathfindingWorld
    {
        private struct RequestSlot
        {
            public uint Generation;
            public PathStatus Status;
            public int WaypointCount;
            public bool InUse;
            public bool Cancelled;
            public bool SuppressCompletedEvent;
            public int TouchedChunkCount;
        }

        private sealed class AreaVolumePriorityComparer : IComparer<int>
        {
            public AreaVolumeSlot[] Slots = Array.Empty<AreaVolumeSlot>();

            public int Compare(int a, int b) => Slots[a].Descriptor.Priority.CompareTo(Slots[b].Descriptor.Priority);
        }

        private sealed class AsyncPendingContinuation
        {
            public uint Generation;
            public TaskCompletionSource<PathQueryResult> Tcs = null!;
            public CancellationTokenRegistration CancellationRegistration;
        }

        private struct TouchedChunkRecord
        {
            public int3 ChunkCoord;
            public uint Version;
        }

        private struct ObstacleSlot
        {
            public uint Generation;
            public bool InUse;
            public ObstacleDescriptor Descriptor;
            public Bounds LastBounds;
        }

        private struct AreaVolumeSlot
        {
            public uint Generation;
            public bool InUse;
            public AreaVolumeDescriptor Descriptor;
            public Bounds LastBounds;
        }

        private const int MaxTouchedChunksPerPath = 32;
        private const int InitialRequestSlotCapacity = 256;
        private const int InitialObstacleCapacity = 64;
        private const int InitialAreaVolumeCapacity = 64;

        private readonly VoxelVolumeData _volume;
        private readonly PathfindingSettings _settings;
        private readonly PathfindingScratchPool _scratchPool;
        private readonly HpaPortalGraph _portalGraph;
        private readonly LocalAvoidanceSimulation _avoidance;
        private bool _portalGraphBuilt;

        private ILogger<PathfindingWorld>? _logger;
        private RequestSlot[] _requestSlots;
        private readonly Dictionary<int, AsyncPendingContinuation> _asyncContinuations = new();
        private readonly ConcurrentQueue<PathRequestHandle> _pendingAsyncCancellations = new();
        private PathWaypoint[] _resultWaypoints;
        private TouchedChunkRecord[] _touchedChunks;
        private readonly Queue<int> _freeRequestSlots;
        private readonly Queue<PendingQuery> _pendingQueue;

        private NativeList<PendingQuery> _activeBatchQueries;
        private NativeArray<PathWaypoint> _batchWaypointBuffer;
        private NativeArray<BatchQueryResult> _batchResults;
        private JobHandle _activeBatchHandle;
        private bool _hasActiveBatch;

        private ObstacleSlot[] _obstacleSlots;
        private readonly Queue<int> _freeObstacleSlots;
        private AreaVolumeSlot[] _areaVolumeSlots;
        private readonly Queue<int> _freeAreaVolumeSlots;
        private readonly List<int> _overlappingAreaScratch;
        private readonly AreaVolumePriorityComparer _areaPriorityComparer = new();
        private readonly Queue<int3> _dirtyChunkQueue;
        private readonly Dictionary<int3, bool> _dirtyChunkRequiresDerived;
        private readonly List<int3> _dirtyScratchList;
        private readonly HashSet<object> _activeCrowdBorrowers = new();
        private readonly List<int3> _dirtyDerivedList;
        private readonly List<int> _activeCompletedSlots;

        private uint _nextGeneration = 1u;
        private int _areaOnlyRebuildCount;
        private int _fullDerivedRebuildCount;
        private bool _disposed;

        internal VoxelVolumeData Volume => _volume;
        internal PathfindingSettings Settings => _settings;
        internal int AreaOnlyRebuildCount => _areaOnlyRebuildCount;
        internal int FullDerivedRebuildCount => _fullDerivedRebuildCount;
        internal int HpaSolveCount { get; private set; }
        internal int DirectSolveCount { get; private set; }

        public uint WorldVersion => _volume.WorldVersion;
        public float VoxelSize => _volume.VoxelSize;
        public LocalAvoidanceSimulation Avoidance => _avoidance;
        ILocalAvoidanceSimulation IPathfindingWorld.Avoidance => _avoidance;
        public int PendingRequestCount => _pendingQueue.Count + (_hasActiveBatch ? _activeBatchQueries.Length : 0);
        public int ActiveChunkCount => _volume.TotalChunkCount;
        public int AllocatedDynamicChunkCount => _volume.AllocatedDynamicChunkCount;
        public int DirtyChunkCount => _dirtyChunkQueue.Count;

        public event Action<PathCompletedEventArgs>? PathCompleted;
        public event Action<PathInvalidatedEventArgs>? PathInvalidated;
        public event Action<uint>? VolumeUpdated;

        public static PathfindingWorldBuilder FromAsset(NavigationVolumeAsset? asset) => new(asset);

        public static PathfindingWorldBuilder Empty(Bounds worldBounds, float voxelSize = 0.5f) =>
            new(worldBounds, voxelSize);

        public static PathfindingWorldBuilder Empty(NavBounds worldBounds, float voxelSize = 0.5f) =>
            new(worldBounds.ToBounds(), voxelSize);

        public PathfindingWorld(NavigationVolumeAsset? asset, PathfindingSettings? settings = null)
            : this(
                asset != null
                    ? asset.CreateRuntimeVolume()
                    : new VoxelVolumeData(0.5f, float3.zero, int3.zero, int3.zero),
                settings
            ) { }

        public PathfindingWorld(Bounds worldBounds, float voxelSize, PathfindingSettings? settings = null)
            : this(CreateEmptyVolume(worldBounds, voxelSize), settings) { }

        internal PathfindingWorld(VoxelVolumeData volume, PathfindingSettings? settings = null)
        {
            _volume = volume ?? throw new ArgumentNullException(nameof(volume));
            _settings = (settings?.Clone() ?? new PathfindingSettings()).Validate();

            _requestSlots = new RequestSlot[InitialRequestSlotCapacity];
            _resultWaypoints = new PathWaypoint[InitialRequestSlotCapacity * _settings.MaxWaypointsPerPath];
            _touchedChunks = new TouchedChunkRecord[InitialRequestSlotCapacity * MaxTouchedChunksPerPath];
            _freeRequestSlots = new Queue<int>(InitialRequestSlotCapacity);
            for (var i = 0; i < InitialRequestSlotCapacity; i++)
            {
                _freeRequestSlots.Enqueue(i);
            }

            _pendingQueue = new Queue<PendingQuery>(InitialRequestSlotCapacity);
            _obstacleSlots = new ObstacleSlot[InitialObstacleCapacity];
            _freeObstacleSlots = new Queue<int>(InitialObstacleCapacity);
            for (var i = 0; i < InitialObstacleCapacity; i++)
            {
                _freeObstacleSlots.Enqueue(i);
            }

            _areaVolumeSlots = new AreaVolumeSlot[InitialAreaVolumeCapacity];
            _freeAreaVolumeSlots = new Queue<int>(InitialAreaVolumeCapacity);
            for (var i = 0; i < InitialAreaVolumeCapacity; i++)
            {
                _freeAreaVolumeSlots.Enqueue(i);
            }

            _overlappingAreaScratch = new List<int>(16);
            _dirtyChunkQueue = new Queue<int3>(64);
            _dirtyChunkRequiresDerived = new Dictionary<int3, bool>(64);
            _dirtyScratchList = new List<int3>(64);
            _dirtyDerivedList = new List<int3>(64);
            _activeCompletedSlots = new List<int>(InitialRequestSlotCapacity);

            try
            {
                _scratchPool = new PathfindingScratchPool();
                _portalGraph = new HpaPortalGraph();
                _avoidance = new LocalAvoidanceSimulation(_settings.Avoidance);
                _activeBatchQueries = new NativeList<PendingQuery>(_settings.MaxQueriesPerFrame, Allocator.Persistent);
                _batchWaypointBuffer = new NativeArray<PathWaypoint>(
                    _settings.MaxQueriesPerFrame * _settings.MaxWaypointsPerPath,
                    Allocator.Persistent
                );
                _batchResults = new NativeArray<BatchQueryResult>(_settings.MaxQueriesPerFrame, Allocator.Persistent);
            }
            catch
            {
                if (_activeBatchQueries.IsCreated)
                {
                    _activeBatchQueries.Dispose();
                }

                if (_batchWaypointBuffer.IsCreated)
                {
                    _batchWaypointBuffer.Dispose();
                }

                if (_batchResults.IsCreated)
                {
                    _batchResults.Dispose();
                }

                _avoidance?.Dispose();
                _portalGraph?.Dispose();
                _scratchPool?.Dispose();
                throw;
            }
        }

        public void Construct(ILogger<PathfindingWorld>? logger) => _logger = logger;

        public PathRequestHandle RequestPath(NavVec3 start, NavVec3 goal, in AgentProfile profile) =>
            RequestPath(start.ToFloat3(), goal.ToFloat3(), in profile);

        public PathRequestHandle RequestPath(float3 start, float3 goal, in AgentProfile profile) =>
            RequestPathInternal(start, goal, in profile, suppressCompletedEvent: false);

        private PathRequestHandle RequestPathInternal(
            float3 start,
            float3 goal,
            in AgentProfile profile,
            bool suppressCompletedEvent
        )
        {
            ThrowIfDisposed();
            var slotIndex = AllocateRequestSlot();
            var gen = NextGeneration();
            _requestSlots[slotIndex] = new RequestSlot
            {
                Generation = gen,
                Status = PathStatus.Pending,
                WaypointCount = 0,
                InUse = true,
                Cancelled = false,
                SuppressCompletedEvent = suppressCompletedEvent,
                TouchedChunkCount = 0,
            };

            _pendingQueue.Enqueue(
                new PendingQuery
                {
                    SlotIndex = slotIndex,
                    Generation = gen,
                    Start = start,
                    Goal = goal,
                    Profile = profile,
                }
            );

            return new PathRequestHandle(slotIndex, gen);
        }

        public ValueTask<PathQueryResult> FindPathAsync(
            NavVec3 start,
            NavVec3 goal,
            in AgentProfile profile,
            CancellationToken cancellationToken = default
        ) => FindPathAsync(start.ToFloat3(), goal.ToFloat3(), in profile, cancellationToken);

        public ValueTask<PathQueryResult> FindPathAsync(
            float3 start,
            float3 goal,
            in AgentProfile profile,
            CancellationToken cancellationToken = default
        )
        {
            ThrowIfDisposed();
            if (cancellationToken.IsCancellationRequested)
            {
                return new ValueTask<PathQueryResult>(Task.FromCanceled<PathQueryResult>(cancellationToken));
            }

            var handle = RequestPathInternal(start, goal, in profile, suppressCompletedEvent: true);
            var tcs = new TaskCompletionSource<PathQueryResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cont = new AsyncPendingContinuation { Generation = handle._generation, Tcs = tcs };
            if (cancellationToken.CanBeCanceled)
            {
                cont.CancellationRegistration = cancellationToken.Register(() =>
                {
                    _pendingAsyncCancellations.Enqueue(handle);
                    tcs.TrySetCanceled(cancellationToken);
                });
            }

            _asyncContinuations[handle._index] = cont;
            return new ValueTask<PathQueryResult>(tcs.Task);
        }

        public bool CancelRequest(PathRequestHandle handle)
        {
            ThrowIfDisposed();
            return CancelRequestInternal(handle, setCancelledResult: true);
        }

        private bool CancelRequestInternal(PathRequestHandle handle, bool setCancelledResult)
        {
            if (!IsValidRequest(handle))
            {
                return false;
            }

            if (_asyncContinuations.TryGetValue(handle._index, out var cont) && cont.Generation == handle._generation)
            {
                _asyncContinuations.Remove(handle._index);
                cont.CancellationRegistration.Dispose();
                if (setCancelledResult)
                {
                    cont.Tcs.TrySetResult(PathQueryResult.EmptyCancelled);
                }
            }

            ref var slot = ref _requestSlots[handle._index];
            slot.Cancelled = true;
            slot.Status = PathStatus.Cancelled;
            slot.InUse = false;
            slot.SuppressCompletedEvent = false;
            slot.WaypointCount = 0;
            slot.TouchedChunkCount = 0;
            _freeRequestSlots.Enqueue(handle._index);
            return true;
        }

        private void DrainPendingAsyncCancellations()
        {
            while (_pendingAsyncCancellations.TryDequeue(out var handle))
            {
                CancelRequestInternal(handle, setCancelledResult: false);
            }
        }

        public bool TryGetResult(PathRequestHandle handle, out PathResultView result)
        {
            ThrowIfDisposed();
            if (!IsValidRequest(handle))
            {
                result = default;
                return false;
            }

            ref var slot = ref _requestSlots[handle._index];
            if (slot.Status == PathStatus.Pending)
            {
                result = default;
                return false;
            }

            var start = handle._index * _settings.MaxWaypointsPerPath;
            var span = new ReadOnlySpan<PathWaypoint>(_resultWaypoints, start, slot.WaypointCount);
            result = new PathResultView(slot.Status, span);
            return true;
        }

        public void ReleaseHandle(PathRequestHandle handle)
        {
            if (_disposed || !IsValidRequest(handle))
            {
                return;
            }

            ref var slot = ref _requestSlots[handle._index];
            slot.InUse = false;
            slot.Cancelled = true;
            slot.SuppressCompletedEvent = false;
            slot.WaypointCount = 0;
            slot.TouchedChunkCount = 0;
            _freeRequestSlots.Enqueue(handle._index);
        }

        public PathStatus FindPathImmediate(
            NavVec3 start,
            NavVec3 goal,
            in AgentProfile profile,
            List<PathWaypoint> destination
        ) => FindPathImmediate(start.ToFloat3(), goal.ToFloat3(), in profile, destination);

        public PathStatus FindPathImmediate(
            float3 start,
            float3 goal,
            in AgentProfile profile,
            List<PathWaypoint> destination
        )
        {
            ThrowIfDisposed();
            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            CompleteActiveBatchIfNeeded();
            destination.Clear();

            if (!math.all(math.isfinite(start)) || !math.all(math.isfinite(goal)))
            {
                return PathStatus.Unreachable;
            }

            var ro = _volume.AsReadOnly();
            var startChunk = VoxelMathUnity.VoxelToChunk(ro.WorldToVoxel(start));
            var goalChunk = VoxelMathUnity.VoxelToChunk(ro.WorldToVoxel(goal));
            var chunkDist = math.cmax(math.abs(goalChunk - startChunk));

            if (_settings.UseHpaStar && chunkDist > _settings.HpaChunkDistanceThreshold)
            {
                EnsurePortalGraphBuilt();
                HpaSolveCount++;
                return HpaAStarSolver.SolveWithChannel(
                    in ro,
                    _portalGraph,
                    start,
                    goal,
                    in profile,
                    _settings.MaxNodeExpansions,
                    destination,
                    out _
                );
            }

            DirectSolveCount++;
            PathStatus status;
            unsafe
            {
                var scratchPtr = (ThreadScratchSlot*)
                    Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafePtr(_scratchPool.Slots);
                ref var scratch = ref *scratchPtr;

                status = BatchPathfindingJob.SolveWithScratch(
                    in ro,
                    start,
                    goal,
                    in profile,
                    _settings.MaxNodeExpansions,
                    ref scratch,
                    out _
                );

                var totalWaypoints = scratch.OutWaypoints.Length;
                var count = math.min(totalWaypoints, _settings.MaxWaypointsPerPath);
                if (status == PathStatus.Complete && totalWaypoints > _settings.MaxWaypointsPerPath)
                {
                    status = PathStatus.Partial;
                }

                for (var i = 0; i < count; i++)
                {
                    destination.Add(scratch.OutWaypoints[i]);
                }
            }

            return status;
        }

        public ObstacleHandle AddObstacle(in ObstacleDescriptor descriptor)
        {
            ThrowIfDisposed();
            var idx = AllocateObstacleSlot();
            var gen = NextGeneration();
            var bounds = descriptor.ComputeWorldBounds().ToBounds();
            _obstacleSlots[idx] = new ObstacleSlot
            {
                Generation = gen,
                InUse = true,
                Descriptor = descriptor,
                LastBounds = bounds,
            };
            EnqueueDirtyBounds(bounds, requiresDerived: descriptor.IsBlocking);
            return new ObstacleHandle(idx, gen);
        }

        public void UpdateObstacle(ObstacleHandle handle, in ObstacleDescriptor descriptor)
        {
            ThrowIfDisposed();
            if (!IsValidObstacle(handle))
            {
                return;
            }

            ref var slot = ref _obstacleSlots[handle._index];
            var prevBounds = slot.LastBounds;
            var prevBlocking = slot.Descriptor.IsBlocking;
            var nextBounds = descriptor.ComputeWorldBounds().ToBounds();
            slot.Descriptor = descriptor;
            slot.LastBounds = nextBounds;
            var reqDerived = prevBlocking || descriptor.IsBlocking;
            EnqueueDirtyBounds(prevBounds, requiresDerived: reqDerived);
            EnqueueDirtyBounds(nextBounds, requiresDerived: reqDerived);
        }

        public void RemoveObstacle(ObstacleHandle handle)
        {
            ThrowIfDisposed();
            if (!IsValidObstacle(handle))
            {
                return;
            }

            ref var slot = ref _obstacleSlots[handle._index];
            var prevBounds = slot.LastBounds;
            var wasBlocking = slot.Descriptor.IsBlocking;
            slot.InUse = false;
            _freeObstacleSlots.Enqueue(handle._index);
            EnqueueDirtyBounds(prevBounds, requiresDerived: wasBlocking);
        }

        public AreaVolumeHandle AddAreaVolume(in AreaVolumeDescriptor descriptor)
        {
            ThrowIfDisposed();
            var idx = AllocateAreaVolumeSlot();
            var gen = NextGeneration();
            var bounds = descriptor.ComputeWorldBounds().ToBounds();
            _areaVolumeSlots[idx] = new AreaVolumeSlot
            {
                Generation = gen,
                InUse = true,
                Descriptor = descriptor,
                LastBounds = bounds,
            };
            EnqueueDirtyBounds(bounds, requiresDerived: false);
            return new AreaVolumeHandle(idx, gen);
        }

        public void UpdateAreaVolume(AreaVolumeHandle handle, in AreaVolumeDescriptor descriptor)
        {
            ThrowIfDisposed();
            if (!IsValidAreaVolume(handle))
            {
                return;
            }

            ref var slot = ref _areaVolumeSlots[handle._index];
            var prevBounds = slot.LastBounds;
            var nextBounds = descriptor.ComputeWorldBounds().ToBounds();
            slot.Descriptor = descriptor;
            slot.LastBounds = nextBounds;
            EnqueueDirtyBounds(prevBounds, requiresDerived: false);
            EnqueueDirtyBounds(nextBounds, requiresDerived: false);
        }

        public void RemoveAreaVolume(AreaVolumeHandle handle)
        {
            ThrowIfDisposed();
            if (!IsValidAreaVolume(handle))
            {
                return;
            }

            ref var slot = ref _areaVolumeSlots[handle._index];
            var prevBounds = slot.LastBounds;
            slot.InUse = false;
            _freeAreaVolumeSlots.Enqueue(handle._index);
            EnqueueDirtyBounds(prevBounds, requiresDerived: false);
        }

        public void MarkRegionDirty(NavBounds worldBounds) => MarkRegionDirty(worldBounds.ToBounds());

        public void MarkRegionDirty(Bounds worldBounds)
        {
            ThrowIfDisposed();
            EnqueueDirtyBounds(worldBounds, requiresDerived: true);
        }

        public void StepAvoidance(float deltaTime)
        {
            ThrowIfDisposed();
            if (_avoidance.ActiveAgentCount == 0)
            {
                return;
            }

            var ro = _volume.AsReadOnly();
            _avoidance.Step(deltaTime, in ro);
        }

        public void Tick()
        {
            ThrowIfDisposed();

            // 0. Drain thread-safe async cancellations before collecting or dispatching
            DrainPendingAsyncCancellations();

            // 1. Collect previous frame's async batch
            if (_hasActiveBatch)
            {
                _activeBatchHandle.Complete();
                _hasActiveBatch = false;
                CollectCompletedBatch();
            }

            // 2. Process dirty chunks within frame budget
            if (_dirtyChunkQueue.Count > 0)
            {
                ProcessDirtyChunksWithinBudget();
            }

            // 3. Dispatch next async batch
            DispatchNextBatch();
        }

        private void CompleteActiveBatchIfNeeded()
        {
            if (_hasActiveBatch)
            {
                _activeBatchHandle.Complete();
                _hasActiveBatch = false;
                CollectCompletedBatch();
            }
        }

        private void CollectCompletedBatch()
        {
            var count = _activeBatchQueries.Length;
            var stride = _settings.MaxWaypointsPerPath;
            var ro = _volume.AsReadOnly();

            for (var i = 0; i < count; i++)
            {
                var res = _batchResults[i];
                if (res.SlotIndex < 0 || res.SlotIndex >= _requestSlots.Length)
                {
                    continue;
                }

                ref var slot = ref _requestSlots[res.SlotIndex];
                if (!slot.InUse || slot.Cancelled || slot.Generation != res.Generation)
                {
                    continue;
                }

                slot.Status = res.Status;
                slot.WaypointCount = res.WaypointCount;

                var dstBase = res.SlotIndex * stride;
                var srcBase = i * stride;
                for (var w = 0; w < res.WaypointCount; w++)
                {
                    _resultWaypoints[dstBase + w] = _batchWaypointBuffer[srcBase + w];
                }

                if (slot.SuppressCompletedEvent)
                {
                    if (
                        _asyncContinuations.TryGetValue(res.SlotIndex, out var cont)
                        && cont.Generation == res.Generation
                    )
                    {
                        _asyncContinuations.Remove(res.SlotIndex);
                        cont.CancellationRegistration.Dispose();
                        if (!cont.Tcs.Task.IsCompleted)
                        {
                            var copy =
                                res.WaypointCount > 0
                                    ? new PathWaypoint[res.WaypointCount]
                                    : Array.Empty<PathWaypoint>();
                            if (res.WaypointCount > 0)
                            {
                                Array.Copy(_resultWaypoints, dstBase, copy, 0, res.WaypointCount);
                            }

                            cont.Tcs.TrySetResult(new PathQueryResult(res.Status, copy));
                        }
                    }

                    ReleaseHandle(new PathRequestHandle(res.SlotIndex, res.Generation));
                    continue;
                }

                RecordTouchedChunks(res.SlotIndex, dstBase, res.WaypointCount, in ro);
                if (!_activeCompletedSlots.Contains(res.SlotIndex))
                {
                    _activeCompletedSlots.Add(res.SlotIndex);
                }

                PathCompleted?.Invoke(
                    new PathCompletedEventArgs(
                        new PathRequestHandle(res.SlotIndex, res.Generation),
                        res.Status,
                        res.WaypointCount
                    )
                );
            }

            _activeBatchQueries.Clear();
        }

        private void RecordTouchedChunks(int slotIndex, int waypointBase, int waypointCount, in VoxelVolumeReadOnly ro)
        {
            var recBase = slotIndex * MaxTouchedChunksPerPath;
            var recCount = 0;

            for (var w = 0; w < waypointCount && recCount < MaxTouchedChunksPerPath; w++)
            {
                var voxel = ro.WorldToVoxel(_resultWaypoints[waypointBase + w].Position.ToFloat3());
                var chunk = VoxelMathUnity.VoxelToChunk(voxel);

                var exists = false;
                for (var k = 0; k < recCount; k++)
                {
                    if (math.all(_touchedChunks[recBase + k].ChunkCoord == chunk))
                    {
                        exists = true;
                        break;
                    }
                }

                if (!exists)
                {
                    _touchedChunks[recBase + recCount] = new TouchedChunkRecord
                    {
                        ChunkCoord = chunk,
                        Version = ro.GetChunkVersion(chunk),
                    };
                    recCount++;
                }
            }

            _requestSlots[slotIndex].TouchedChunkCount = recCount;
        }

        private void DispatchNextBatch()
        {
            _activeBatchQueries.Clear();
            var limit = _settings.MaxQueriesPerFrame;

            while (_pendingQueue.Count > 0 && _activeBatchQueries.Length < limit)
            {
                var q = _pendingQueue.Dequeue();
                if (
                    q.SlotIndex < 0
                    || q.SlotIndex >= _requestSlots.Length
                    || !_requestSlots[q.SlotIndex].InUse
                    || _requestSlots[q.SlotIndex].Cancelled
                    || _requestSlots[q.SlotIndex].Generation != q.Generation
                )
                {
                    continue;
                }

                _activeBatchQueries.Add(q);
            }

            if (_activeBatchQueries.Length == 0)
            {
                return;
            }

            var job = new BatchPathfindingJob
            {
                Volume = _volume.AsReadOnly(),
                Queries = _activeBatchQueries.AsArray(),
                MaxNodeExpansions = _settings.MaxNodeExpansions,
                MaxWaypointsPerPath = _settings.MaxWaypointsPerPath,
                ScratchSlots = _scratchPool.Slots,
                WaypointBuffer = _batchWaypointBuffer,
                Results = _batchResults,
            };

            _activeBatchHandle = job.Schedule(_activeBatchQueries, 1);
            _hasActiveBatch = true;
        }

        private void EnqueueDirtyBounds(Bounds bounds, bool requiresDerived)
        {
            var margin = requiresDerived ? _volume.VoxelSize * 2f : _volume.VoxelSize * 0.5f;
            var minPos = (float3)bounds.min - new float3(margin);
            var maxPos = (float3)bounds.max + new float3(margin);

            var minChunk = VoxelMathUnity.VoxelToChunk(
                VoxelMathUnity.WorldToVoxel(minPos, _volume.Origin, _volume.InvVoxelSize)
            );
            var maxChunk = VoxelMathUnity.VoxelToChunk(
                VoxelMathUnity.WorldToVoxel(maxPos, _volume.Origin, _volume.InvVoxelSize)
            );

            minChunk = math.max(minChunk, _volume.MinChunk);
            maxChunk = math.min(maxChunk, _volume.MaxChunk);

            for (var cz = minChunk.z; cz <= maxChunk.z; cz++)
            {
                for (var cy = minChunk.y; cy <= maxChunk.y; cy++)
                {
                    for (var cx = minChunk.x; cx <= maxChunk.x; cx++)
                    {
                        var c = new int3(cx, cy, cz);
                        if (_dirtyChunkRequiresDerived.TryGetValue(c, out var existing))
                        {
                            if (requiresDerived && !existing)
                            {
                                _dirtyChunkRequiresDerived[c] = true;
                            }
                        }
                        else
                        {
                            _dirtyChunkRequiresDerived.Add(c, requiresDerived);
                            _dirtyChunkQueue.Enqueue(c);
                        }
                    }
                }
            }
        }

        private void ProcessDirtyChunksWithinBudget()
        {
            _dirtyScratchList.Clear();
            _dirtyDerivedList.Clear();
            var budget = _settings.MaxDirtyChunksPerFrame;

            while (_dirtyChunkQueue.Count > 0 && _dirtyScratchList.Count < budget)
            {
                var c = _dirtyChunkQueue.Dequeue();
                var requiresDerived = _dirtyChunkRequiresDerived.TryGetValue(c, out var flag) && flag;
                _dirtyChunkRequiresDerived.Remove(c);
                _dirtyScratchList.Add(c);
                if (requiresDerived)
                {
                    _dirtyDerivedList.Add(c);
                }
            }

            if (_dirtyScratchList.Count == 0)
            {
                return;
            }

            // Pass A: Restore Dynamic Layer from Static Layer and rasterize overlapping obstacles & area volumes
            for (var i = 0; i < _dirtyScratchList.Count; i++)
            {
                var chunkCoord = _dirtyScratchList[i];
                _volume.RestoreDynamicChunkFromStatic(chunkCoord);
                var rasterizedBlocking = RasterizeObstaclesAndAreasIntoChunk(chunkCoord);
                if (rasterizedBlocking && !_dirtyDerivedList.Contains(chunkCoord))
                {
                    _dirtyDerivedList.Add(chunkCoord);
                }
            }

            // Pass B: Local SurfaceMask & Clearance rebuild only for geometry-dirty chunks; AreaOnly chunks skip Pass B
            if (_dirtyDerivedList.Count > 0)
            {
                var nativeChunks = new NativeArray<int3>(_dirtyDerivedList.Count, Allocator.Temp);
                try
                {
                    for (var i = 0; i < _dirtyDerivedList.Count; i++)
                    {
                        nativeChunks[i] = _dirtyDerivedList[i];
                    }

                    _volume.RebuildDerivedFieldsForChunks(nativeChunks, syncToStatic: false);
                    _fullDerivedRebuildCount += _dirtyDerivedList.Count;
                }
                finally
                {
                    nativeChunks.Dispose();
                }
            }

            var areaOnlyCount = _dirtyScratchList.Count - _dirtyDerivedList.Count;
            if (areaOnlyCount > 0)
            {
                for (var i = 0; i < _dirtyScratchList.Count; i++)
                {
                    var c = _dirtyScratchList[i];
                    if (!_dirtyDerivedList.Contains(c))
                    {
                        _volume.BumpChunkVersionOnly(c);
                    }
                }

                _areaOnlyRebuildCount += areaOnlyCount;
            }

            // Pass C: Local HPA* portal rebuild for dirty chunks + 6-neighbors
            if (_portalGraphBuilt)
            {
                _portalGraph.RebuildLocalChunks(_volume, _dirtyScratchList);
            }

            // Pass D: Version increment & selective PathInvalidated notification
            _volume.IncrementWorldVersion();
            VolumeUpdated?.Invoke(_volume.WorldVersion);

            // Selective PathInvalidated notification: only paths whose touched chunk version changed
            NotifyInvalidatedPaths();
        }

        private bool RasterizeObstaclesAndAreasIntoChunk(int3 chunkCoord)
        {
            var chunkMinWorld = _volume.Origin + (float3)(chunkCoord * VoxelGridCoord.ChunkSize) * _volume.VoxelSize;
            var chunkSizeWorld = new float3(VoxelGridCoord.ChunkSize * _volume.VoxelSize);
            var chunkBounds = new Bounds(chunkMinWorld + chunkSizeWorld * 0.5f, chunkSizeWorld);

            var hasObstacleOverlap = false;
            for (var i = 0; i < _obstacleSlots.Length; i++)
            {
                if (_obstacleSlots[i].InUse && _obstacleSlots[i].LastBounds.Intersects(chunkBounds))
                {
                    hasObstacleOverlap = true;
                    break;
                }
            }

            _overlappingAreaScratch.Clear();
            for (var i = 0; i < _areaVolumeSlots.Length; i++)
            {
                if (_areaVolumeSlots[i].InUse && _areaVolumeSlots[i].LastBounds.Intersects(chunkBounds))
                {
                    _overlappingAreaScratch.Add(i);
                }
            }

            if (!hasObstacleOverlap && _overlappingAreaScratch.Count == 0)
            {
                return false;
            }

            var dynIdx = _volume.EnsureDynamicAllocated(chunkCoord);
            var dynBase = dynIdx * VoxelGridCoord.VoxelsPerChunk;
            var vOrigin = chunkCoord * VoxelGridCoord.ChunkSize;
            var rasterizedBlockingObstacle = false;

            if (hasObstacleOverlap)
            {
                for (var oi = 0; oi < _obstacleSlots.Length; oi++)
                {
                    if (!_obstacleSlots[oi].InUse || !_obstacleSlots[oi].LastBounds.Intersects(chunkBounds))
                    {
                        continue;
                    }

                    var desc = _obstacleSlots[oi].Descriptor;
                    var oBounds = _obstacleSlots[oi].LastBounds;
                    var minV = math.max(
                        vOrigin,
                        VoxelMathUnity.WorldToVoxel(oBounds.min, _volume.Origin, _volume.InvVoxelSize)
                    );
                    var maxV = math.min(
                        vOrigin + new int3(VoxelGridCoord.ChunkSize - 1),
                        VoxelMathUnity.WorldToVoxel(oBounds.max, _volume.Origin, _volume.InvVoxelSize)
                    );

                    for (var z = minV.z; z <= maxV.z; z++)
                    {
                        for (var y = minV.y; y <= maxV.y; y++)
                        {
                            for (var x = minV.x; x <= maxV.x; x++)
                            {
                                var v = new int3(x, y, z);
                                var center = VoxelMathUnity.VoxelCenterToWorld(v, _volume.Origin, _volume.VoxelSize);
                                if (!desc.ContainsPoint(center.ToNavVec3()))
                                {
                                    continue;
                                }

                                var local = v - vOrigin;
                                var morton = VoxelMathUnity.EncodeMorton(local);
                                if (desc.IsBlocking)
                                {
                                    _volume.DynamicVoxels[dynBase + morton] = VoxelCell.Pack(
                                        VoxelOccupancy.SolidDynamic,
                                        0,
                                        0,
                                        0,
                                        desc.AreaId,
                                        0
                                    );
                                    rasterizedBlockingObstacle = true;
                                }
                                else
                                {
                                    var prev = _volume.DynamicVoxels[dynBase + morton];
                                    if (prev.IsEmpty)
                                    {
                                        _volume.DynamicVoxels[dynBase + morton] = VoxelCell.Pack(
                                            VoxelOccupancy.Empty,
                                            prev.SurfaceMask,
                                            prev.QuantizedNormal,
                                            prev.Clearance,
                                            desc.AreaId,
                                            prev.Flags
                                        );
                                    }
                                }
                            }
                        }
                    }
                }
            }

            if (_overlappingAreaScratch.Count > 0)
            {
                // Apply overlapping area volumes in ascending Priority order so higher Priority wins deterministically
                _areaPriorityComparer.Slots = _areaVolumeSlots;
                _overlappingAreaScratch.Sort(_areaPriorityComparer);

                for (var ai = 0; ai < _overlappingAreaScratch.Count; ai++)
                {
                    var slotIdx = _overlappingAreaScratch[ai];
                    var desc = _areaVolumeSlots[slotIdx].Descriptor;
                    var aBounds = _areaVolumeSlots[slotIdx].LastBounds;
                    var minV = math.max(
                        vOrigin,
                        VoxelMathUnity.WorldToVoxel(aBounds.min, _volume.Origin, _volume.InvVoxelSize)
                    );
                    var maxV = math.min(
                        vOrigin + new int3(VoxelGridCoord.ChunkSize - 1),
                        VoxelMathUnity.WorldToVoxel(aBounds.max, _volume.Origin, _volume.InvVoxelSize)
                    );

                    for (var z = minV.z; z <= maxV.z; z++)
                    {
                        for (var y = minV.y; y <= maxV.y; y++)
                        {
                            for (var x = minV.x; x <= maxV.x; x++)
                            {
                                var v = new int3(x, y, z);
                                var center = VoxelMathUnity.VoxelCenterToWorld(v, _volume.Origin, _volume.VoxelSize);
                                if (!desc.ContainsPoint(center.ToNavVec3()))
                                {
                                    continue;
                                }

                                var local = v - vOrigin;
                                var morton = VoxelMathUnity.EncodeMorton(local);
                                var prev = _volume.DynamicVoxels[dynBase + morton];
                                if (prev.IsEmpty)
                                {
                                    _volume.DynamicVoxels[dynBase + morton] = VoxelCell.Pack(
                                        VoxelOccupancy.Empty,
                                        prev.SurfaceMask,
                                        prev.QuantizedNormal,
                                        prev.Clearance,
                                        desc.AreaId,
                                        prev.Flags
                                    );
                                }
                            }
                        }
                    }
                }
            }

            return rasterizedBlockingObstacle;
        }

        private void NotifyInvalidatedPaths()
        {
            if (PathInvalidated == null || _activeCompletedSlots.Count == 0)
            {
                return;
            }

            for (var i = _activeCompletedSlots.Count - 1; i >= 0; i--)
            {
                var slotIdx = _activeCompletedSlots[i];
                ref var slot = ref _requestSlots[slotIdx];
                if (!slot.InUse || slot.Cancelled)
                {
                    _activeCompletedSlots.RemoveAt(i);
                    continue;
                }

                var recBase = slotIdx * MaxTouchedChunksPerPath;
                var invalidated = false;
                for (var k = 0; k < slot.TouchedChunkCount; k++)
                {
                    var rec = _touchedChunks[recBase + k];
                    if (_volume.GetChunkVersion(rec.ChunkCoord) != rec.Version)
                    {
                        invalidated = true;
                        break;
                    }
                }

                if (invalidated)
                {
                    _activeCompletedSlots.RemoveAt(i);
                    PathInvalidated.Invoke(
                        new PathInvalidatedEventArgs(
                            new PathRequestHandle(slotIdx, slot.Generation),
                            _volume.WorldVersion
                        )
                    );
                }
            }
        }

        private int AllocateRequestSlot()
        {
            if (_freeRequestSlots.Count > 0)
            {
                return _freeRequestSlots.Dequeue();
            }

            var oldLen = _requestSlots.Length;
            var newLen = oldLen * 2;
            Array.Resize(ref _requestSlots, newLen);
            Array.Resize(ref _resultWaypoints, newLen * _settings.MaxWaypointsPerPath);
            Array.Resize(ref _touchedChunks, newLen * MaxTouchedChunksPerPath);
            for (var i = oldLen; i < newLen; i++)
            {
                _freeRequestSlots.Enqueue(i);
            }

            return _freeRequestSlots.Dequeue();
        }

        private int AllocateObstacleSlot()
        {
            if (_freeObstacleSlots.Count > 0)
            {
                return _freeObstacleSlots.Dequeue();
            }

            var oldLen = _obstacleSlots.Length;
            var newLen = oldLen * 2;
            Array.Resize(ref _obstacleSlots, newLen);
            for (var i = oldLen; i < newLen; i++)
            {
                _freeObstacleSlots.Enqueue(i);
            }

            return _freeObstacleSlots.Dequeue();
        }

        private int AllocateAreaVolumeSlot()
        {
            if (_freeAreaVolumeSlots.Count > 0)
            {
                return _freeAreaVolumeSlots.Dequeue();
            }

            var oldLen = _areaVolumeSlots.Length;
            var newLen = oldLen * 2;
            Array.Resize(ref _areaVolumeSlots, newLen);
            for (var i = oldLen; i < newLen; i++)
            {
                _freeAreaVolumeSlots.Enqueue(i);
            }

            return _freeAreaVolumeSlots.Dequeue();
        }

        private bool IsValidRequest(PathRequestHandle handle) =>
            handle.IsValid
            && handle._index >= 0
            && handle._index < _requestSlots.Length
            && _requestSlots[handle._index].InUse
            && _requestSlots[handle._index].Generation == handle._generation;

        private bool IsValidObstacle(ObstacleHandle handle) =>
            handle.IsValid
            && handle._index >= 0
            && handle._index < _obstacleSlots.Length
            && _obstacleSlots[handle._index].InUse
            && _obstacleSlots[handle._index].Generation == handle._generation;

        private bool IsValidAreaVolume(AreaVolumeHandle handle) =>
            handle.IsValid
            && handle._index >= 0
            && handle._index < _areaVolumeSlots.Length
            && _areaVolumeSlots[handle._index].InUse
            && _areaVolumeSlots[handle._index].Generation == handle._generation;

        private uint NextGeneration()
        {
            var g = _nextGeneration++;
            if (g == 0u)
            {
                g = _nextGeneration++;
            }

            return g;
        }

        internal void RegisterCrowdBorrower(object borrower)
        {
            ThrowIfDisposed();
            _activeCrowdBorrowers.Add(borrower);
        }

        internal void UnregisterCrowdBorrower(object borrower)
        {
            _activeCrowdBorrowers.Remove(borrower);
        }

        internal void CompletePendingReadsForBorrower()
        {
            if (_disposed)
            {
                return;
            }

            if (_hasActiveBatch)
            {
                _hasActiveBatch = false;
                _activeBatchHandle.Complete();
            }
        }

        internal void NotifyBorrowerVolumeMutated(ReadOnlySpan<int3> dirtyChunks)
        {
            if (_disposed || !_portalGraphBuilt || dirtyChunks.Length == 0)
            {
                return;
            }

            _dirtyScratchList.Clear();
            for (var i = 0; i < dirtyChunks.Length; i++)
            {
                _dirtyScratchList.Add(dirtyChunks[i]);
            }

            _portalGraph.RebuildLocalChunks(_volume, _dirtyScratchList);
        }

        private static VoxelVolumeData CreateEmptyVolume(Bounds worldBounds, float voxelSize)
        {
            var safeVoxel = math.max(0.05f, voxelSize);
            var invVoxel = 1f / safeVoxel;
            var origin = (float3)worldBounds.min;
            var maxVoxel = (int3)math.ceil((float3)worldBounds.size * invVoxel);
            var maxChunk = VoxelMathUnity.VoxelToChunk(math.max(int3.zero, maxVoxel - new int3(1)));
            return new VoxelVolumeData(safeVoxel, origin, int3.zero, maxChunk, (float3)worldBounds.size);
        }

        internal HpaPortalGraph PortalGraph
        {
            get
            {
                EnsurePortalGraphBuilt();
                return _portalGraph;
            }
        }

        private void EnsurePortalGraphBuilt()
        {
            if (_portalGraphBuilt)
            {
                return;
            }

            _portalGraph.RebuildAll(_volume);
            _portalGraphBuilt = true;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(PathfindingWorld));
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            if (_activeCrowdBorrowers.Count > 0)
            {
                throw new InvalidOperationException(
                    "Cannot dispose PathfindingWorld while one or more CrowdNavigationWorld borrowers are still active."
                );
            }

            _disposed = true;
            try
            {
                if (_hasActiveBatch)
                {
                    _hasActiveBatch = false;
                    _activeBatchHandle.Complete();
                }
            }
            finally
            {
                while (_pendingAsyncCancellations.TryDequeue(out _)) { }

                foreach (var cont in _asyncContinuations.Values)
                {
                    cont.CancellationRegistration.Dispose();
                    cont.Tcs.TrySetResult(PathQueryResult.EmptyCancelled);
                }

                _asyncContinuations.Clear();
                _logger?.LogDebug("Disposing PathfindingWorld");

                if (_activeBatchQueries.IsCreated)
                {
                    _activeBatchQueries.Dispose();
                }

                if (_batchWaypointBuffer.IsCreated)
                {
                    _batchWaypointBuffer.Dispose();
                }

                if (_batchResults.IsCreated)
                {
                    _batchResults.Dispose();
                }

                _avoidance.Dispose();
                _portalGraph.Dispose();
                _scratchPool.Dispose();
                _volume.Dispose();
            }
        }
    }
}
