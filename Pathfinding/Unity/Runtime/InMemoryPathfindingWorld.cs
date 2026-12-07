using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Pathfinding
{
    public sealed class InMemoryPathfindingWorld : IPathfindingWorld
    {
        private sealed class PendingEntry
        {
            public PathRequestHandle Handle;
            public NavVec3 Start;
            public NavVec3 Goal;
            public AgentProfile Profile;
            public TaskCompletionSource<PathQueryResult>? Tcs;
            public CancellationTokenRegistration CancellationRegistration;
        }

        private sealed class CompletedEntry
        {
            public PathStatus Status;
            public PathWaypoint[] Waypoints = Array.Empty<PathWaypoint>();
        }

        private sealed class InMemoryAvoidance : ILocalAvoidanceSimulation
        {
            private readonly Dictionary<int, (uint Gen, AvoidanceAgentDescriptor Desc, NavVec3 SafeVel)> _agents =
                new();
            private uint _nextGen = 1u;
            private int _nextIdx;

            public InMemoryAvoidance(AvoidanceSettings settings) => Settings = settings;

            public AvoidanceSettings Settings { get; }
            public int ActiveAgentCount => _agents.Count;
            public int SlotCount => _nextIdx;
            public NavVec3 FocusPosition { get; set; }
            public bool HasFocusPosition { get; set; }

            public AvoidanceAgentHandle AddAgent(in AvoidanceAgentDescriptor descriptor)
            {
                var idx = _nextIdx++;
                var gen = _nextGen++;
                _agents[idx] = (gen, descriptor, descriptor.PreferredVelocity);
                return new AvoidanceAgentHandle(idx, gen);
            }

            public bool RemoveAgent(AvoidanceAgentHandle handle)
            {
                if (
                    !handle.IsValid
                    || !_agents.TryGetValue(handle._index, out var entry)
                    || entry.Gen != handle._generation
                )
                {
                    return false;
                }

                _agents.Remove(handle._index);
                return true;
            }

            public bool UpdateAgentState(
                AvoidanceAgentHandle handle,
                NavVec3 position,
                NavVec3 currentVelocity,
                NavVec3 preferredVelocity,
                NavVec3 surfaceNormal = default
            )
            {
                if (
                    !handle.IsValid
                    || !_agents.TryGetValue(handle._index, out var entry)
                    || entry.Gen != handle._generation
                )
                {
                    return false;
                }

                var updated = new AvoidanceAgentDescriptor(
                    position,
                    currentVelocity,
                    preferredVelocity,
                    entry.Desc.Radius,
                    entry.Desc.Height,
                    entry.Desc.MaxSpeed,
                    entry.Desc.TimeHorizon,
                    entry.Desc.NeighborDistance,
                    entry.Desc.MaxNeighbors,
                    entry.Desc.Priority,
                    entry.Desc.LayerMask,
                    entry.Desc.AreaMask,
                    entry.Desc.Mode,
                    surfaceNormal.LengthSquared > 1e-4f ? surfaceNormal : entry.Desc.SurfaceNormal,
                    entry.Desc.Quality
                );
                _agents[handle._index] = (entry.Gen, updated, entry.SafeVel);
                return true;
            }

            public bool UpdateAgentDescriptor(AvoidanceAgentHandle handle, in AvoidanceAgentDescriptor descriptor)
            {
                if (
                    !handle.IsValid
                    || !_agents.TryGetValue(handle._index, out var entry)
                    || entry.Gen != handle._generation
                )
                {
                    return false;
                }

                _agents[handle._index] = (entry.Gen, descriptor, entry.SafeVel);
                return true;
            }

            public bool TryGetSafeVelocity(AvoidanceAgentHandle handle, out NavVec3 safeVelocity)
            {
                if (
                    handle.IsValid
                    && _agents.TryGetValue(handle._index, out var entry)
                    && entry.Gen == handle._generation
                )
                {
                    safeVelocity = entry.SafeVel;
                    return true;
                }

                safeVelocity = NavVec3.Zero;
                return false;
            }

            public void Step(float deltaTime)
            {
                var keys = new List<int>(_agents.Keys);
                for (var i = 0; i < keys.Count; i++)
                {
                    var key = keys[i];
                    var entry = _agents[key];
                    var pref = entry.Desc.PreferredVelocity;
                    var len = pref.Length;
                    var clamped = len > entry.Desc.MaxSpeed && len > 1e-6f ? pref * (entry.Desc.MaxSpeed / len) : pref;
                    _agents[key] = (entry.Gen, entry.Desc, clamped);
                }
            }

            public void Dispose() => _agents.Clear();
        }

        private sealed class InMemoryFlowField : IFlowField
        {
            public InMemoryFlowField(NavVec3 goalWorld, LocomotionMode mode)
            {
                GoalWorld = goalWorld;
                Mode = mode;
            }

            public NavVec3 GoalWorld { get; }
            public LocomotionMode Mode { get; }
            public int CoveredVoxelCount => 1;

            public bool TrySampleDirection(NavVec3 worldPosition, out NavVec3 direction)
            {
                direction = NavVec3.NormalizeSafe(GoalWorld - worldPosition, NavVec3.Zero);
                return true;
            }

            public bool TrySampleCost(NavVec3 worldPosition, out float cost)
            {
                cost = NavVec3.Distance(worldPosition, GoalWorld);
                return true;
            }

            public void Dispose() { }
        }

        private readonly PathfindingSettings _settings;
        private readonly InMemoryAvoidance _avoidance;
        private readonly Queue<PendingEntry> _pending = new();
        private readonly Dictionary<PathRequestHandle, CompletedEntry> _completed = new();
        private readonly Dictionary<ObstacleHandle, ObstacleDescriptor> _obstacles = new();
        private readonly Dictionary<AreaVolumeHandle, AreaVolumeDescriptor> _areaVolumes = new();
        private uint _worldVersion = 1u;
        private uint _nextGen = 1u;
        private int _nextIndex;
        private int _dirtyCount;
        private bool _disposed;

        public InMemoryPathfindingWorld(PathfindingSettings? settings = null)
        {
            _settings = (settings ?? new PathfindingSettings()).Validate();
            _avoidance = new InMemoryAvoidance(_settings.Avoidance);
        }

        public uint WorldVersion => _worldVersion;
        public ILocalAvoidanceSimulation Avoidance => _avoidance;
        public int PendingRequestCount => _pending.Count;
        public int ActiveChunkCount => 1;
        public int AllocatedDynamicChunkCount => _obstacles.Count + _areaVolumes.Count > 0 ? 1 : 0;
        public int DirtyChunkCount => _dirtyCount;

        public event Action<PathCompletedEventArgs>? PathCompleted;
        public event Action<PathInvalidatedEventArgs>? PathInvalidated;
        public event Action<uint>? VolumeUpdated;

        public PathRequestHandle RequestPath(NavVec3 start, NavVec3 goal, in AgentProfile profile)
        {
            ThrowIfDisposed();
            var handle = new PathRequestHandle(_nextIndex++, _nextGen++);
            _pending.Enqueue(
                new PendingEntry
                {
                    Handle = handle,
                    Start = start,
                    Goal = goal,
                    Profile = profile,
                }
            );
            return handle;
        }

        public ValueTask<PathQueryResult> FindPathAsync(
            NavVec3 start,
            NavVec3 goal,
            in AgentProfile profile,
            CancellationToken cancellationToken = default
        )
        {
            ThrowIfDisposed();
            if (cancellationToken.IsCancellationRequested)
            {
                return new ValueTask<PathQueryResult>(Task.FromCanceled<PathQueryResult>(cancellationToken));
            }

            var handle = new PathRequestHandle(_nextIndex++, _nextGen++);
            var tcs = new TaskCompletionSource<PathQueryResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entry = new PendingEntry
            {
                Handle = handle,
                Start = start,
                Goal = goal,
                Profile = profile,
                Tcs = tcs,
            };

            if (cancellationToken.CanBeCanceled)
            {
                entry.CancellationRegistration = cancellationToken.Register(() =>
                {
                    tcs.TrySetCanceled(cancellationToken);
                });
            }

            _pending.Enqueue(entry);
            return new ValueTask<PathQueryResult>(tcs.Task);
        }

        public bool CancelRequest(PathRequestHandle handle)
        {
            ThrowIfDisposed();
            return _completed.Remove(handle);
        }

        public bool TryGetResult(PathRequestHandle handle, out PathResultView result)
        {
            ThrowIfDisposed();
            if (_completed.TryGetValue(handle, out var entry))
            {
                result = new PathResultView(entry.Status, entry.Waypoints);
                return true;
            }

            result = default;
            return false;
        }

        public void ReleaseHandle(PathRequestHandle handle) => _completed.Remove(handle);

        public PathStatus FindPathImmediate(
            NavVec3 start,
            NavVec3 goal,
            in AgentProfile profile,
            List<PathWaypoint> destination
        )
        {
            ThrowIfDisposed();
            if (destination is null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            destination.Clear();
            foreach (var obs in _obstacles.Values)
            {
                if (obs.IsBlocking && (obs.ContainsPoint(start) || obs.ContainsPoint(goal)))
                {
                    return PathStatus.Unreachable;
                }
            }

            var areaId = ResolveAreaId(goal);
            if (!profile.AllowsArea(areaId))
            {
                return PathStatus.Unreachable;
            }

            destination.Add(new PathWaypoint(start, NavVec3.Up, ResolveAreaId(start)));
            destination.Add(new PathWaypoint(goal, NavVec3.Up, areaId));
            return PathStatus.Complete;
        }

        public IFlowField CreateFlowField(NavVec3 goal, in AgentProfile profile, int maxRangeVoxels = 24)
        {
            ThrowIfDisposed();
            return new InMemoryFlowField(goal, profile.Mode);
        }

        public ObstacleHandle AddObstacle(in ObstacleDescriptor descriptor)
        {
            ThrowIfDisposed();
            var handle = new ObstacleHandle(_nextIndex++, _nextGen++);
            _obstacles[handle] = descriptor;
            _dirtyCount++;
            return handle;
        }

        public void UpdateObstacle(ObstacleHandle handle, in ObstacleDescriptor descriptor)
        {
            ThrowIfDisposed();
            if (_obstacles.ContainsKey(handle))
            {
                _obstacles[handle] = descriptor;
                _dirtyCount++;
            }
        }

        public void RemoveObstacle(ObstacleHandle handle)
        {
            ThrowIfDisposed();
            if (_obstacles.Remove(handle))
            {
                _dirtyCount++;
            }
        }

        public AreaVolumeHandle AddAreaVolume(in AreaVolumeDescriptor descriptor)
        {
            ThrowIfDisposed();
            var handle = new AreaVolumeHandle(_nextIndex++, _nextGen++);
            _areaVolumes[handle] = descriptor;
            _dirtyCount++;
            return handle;
        }

        public void UpdateAreaVolume(AreaVolumeHandle handle, in AreaVolumeDescriptor descriptor)
        {
            ThrowIfDisposed();
            if (_areaVolumes.ContainsKey(handle))
            {
                _areaVolumes[handle] = descriptor;
                _dirtyCount++;
            }
        }

        public void RemoveAreaVolume(AreaVolumeHandle handle)
        {
            ThrowIfDisposed();
            if (_areaVolumes.Remove(handle))
            {
                _dirtyCount++;
            }
        }

        public void MarkRegionDirty(NavBounds worldBounds)
        {
            ThrowIfDisposed();
            _dirtyCount++;
        }

        public void StepAvoidance(float deltaTime)
        {
            ThrowIfDisposed();
            _avoidance.Step(deltaTime);
        }

        public void Tick()
        {
            ThrowIfDisposed();

            if (_dirtyCount > 0)
            {
                _dirtyCount = 0;
                _worldVersion++;
                VolumeUpdated?.Invoke(_worldVersion);
                foreach (var handle in _completed.Keys)
                {
                    PathInvalidated?.Invoke(new PathInvalidatedEventArgs(handle, _worldVersion));
                }
            }

            var scratch = new List<PathWaypoint>(4);
            var processed = 0;
            while (_pending.Count > 0 && processed < _settings.MaxQueriesPerFrame)
            {
                var entry = _pending.Dequeue();
                processed++;
                entry.CancellationRegistration.Dispose();

                if (entry.Tcs is not null && entry.Tcs.Task.IsCanceled)
                {
                    continue;
                }

                var status = FindPathImmediate(entry.Start, entry.Goal, in entry.Profile, scratch);
                var waypoints = scratch.ToArray();
                _completed[entry.Handle] = new CompletedEntry { Status = status, Waypoints = waypoints };
                PathCompleted?.Invoke(new PathCompletedEventArgs(entry.Handle, status, waypoints.Length));
                entry.Tcs?.TrySetResult(new PathQueryResult(status, waypoints));
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            while (_pending.Count > 0)
            {
                var entry = _pending.Dequeue();
                entry.CancellationRegistration.Dispose();
                entry.Tcs?.TrySetResult(PathQueryResult.EmptyCancelled);
            }

            _completed.Clear();
            _obstacles.Clear();
            _areaVolumes.Clear();
            _avoidance.Dispose();
        }

        private byte ResolveAreaId(NavVec3 point)
        {
            var found = false;
            var bestPriority = int.MinValue;
            byte bestArea = 0;
            foreach (var vol in _areaVolumes.Values)
            {
                if (vol.ContainsPoint(point) && (!found || vol.Priority >= bestPriority))
                {
                    found = true;
                    bestPriority = vol.Priority;
                    bestArea = vol.AreaId;
                }
            }

            return bestArea;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(InMemoryPathfindingWorld));
            }
        }
    }
}
