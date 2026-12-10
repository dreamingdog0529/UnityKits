using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace UnityKits.Pathfinding.Godot
{
    /// <summary>
    /// Godot の <see cref="NavigationServer3D"/> マップをバックエンドとする <see cref="IPathfindingWorld"/> 実装。
    /// </summary>
    /// <remarks>
    /// 経路探索は <see cref="NavigationServer3D.MapGetPath(Rid, Vector3, Vector3, bool, uint)"/> に委譲し、
    /// <see cref="AgentProfile.AreaMask"/> を Godot の 32bit <c>navigation_layers</c> へ直接マッピングする。
    /// Godot 4 の <see cref="NavigationServer3D"/> 仕様に伴う制約:
    /// <list type="bullet">
    /// <item><description><see cref="AddObstacle"/> / <see cref="UpdateObstacle"/> / <see cref="RemoveObstacle"/> は RVO2 ローカル回避障害物 (<c>Obstacle*</c>) にのみ反映され、<c>MapGetPath</c> の経路遮断および <see cref="ObstacleDescriptor.AreaId"/> には反映されない（経路遮断は <c>NavigationRegion3D</c> 再ベイクまたは <c>navigation_layers</c> 切替で制御する）。<see cref="ObstacleShape.Capsule"/> は垂直円柱として扱う。</description></item>
    /// <item><description><see cref="AddAreaVolume"/> / <see cref="UpdateAreaVolume"/> / <see cref="RemoveAreaVolume"/> / <see cref="MarkRegionDirty"/> はハンドル管理・ダーティ通知・<see cref="WorldVersion"/> 更新のみを行う。</description></item>
    /// <item><description><c>MapGetPath</c> は 2D 多様体 <c>NavigationMesh</c> 上の探索に限定されるため、<see cref="LocomotionMode.Air"/> / <see cref="LocomotionMode.Surface"/> の自由 3D 探索および <see cref="AgentProfile.AreaCosts"/> は非対応。各ウェイポイントの法線は <see cref="NavVec3.Up"/>、<see cref="PathWaypoint.AreaId"/> は <c>0</c> を返す。</description></item>
    /// <item><description><see cref="ActiveChunkCount"/> および <see cref="AllocatedDynamicChunkCount"/> はボクセルチャンクを持たないため、それぞれ登録済み障害物・エリア件数および障害物件数を返す。</description></item>
    /// </list>
    /// </remarks>
    public sealed class GodotPathfindingWorld : IPathfindingWorld
    {
        private const float MinGoalReachTolerance = 0.25f;
        private const float MaxGoalReachTolerance = 1.5f;
        private const float GoalReachRadiusMultiplier = 2.0f;
        private const float BoxProjectionAreaEpsilon = 1e-4f;
        private const int BoxCornerCount = 4;

        private sealed class PendingEntry
        {
            public GodotPathfindingWorld? World;
            public PathRequestHandle Handle;
            public NavVec3 Start;
            public NavVec3 Goal;
            public AgentProfile Profile;
            public TaskCompletionSource<PathQueryResult>? Tcs;
            public CancellationTokenRegistration CancellationRegistration;
            public bool IsCancelled;
        }

        private readonly struct CompletedEntry
        {
            public CompletedEntry(uint generation, PathStatus status, PathWaypoint[] waypoints)
            {
                Generation = generation;
                Status = status;
                Waypoints = waypoints;
            }

            public uint Generation { get; }
            public PathStatus Status { get; }
            public PathWaypoint[] Waypoints { get; }
        }

        private sealed class ObstacleEntry
        {
            public uint Generation;
            public Rid ObstacleRid;
            public ObstacleDescriptor Descriptor;
        }

        private sealed class AreaVolumeEntry
        {
            public uint Generation;
            public AreaVolumeDescriptor Descriptor;
        }

        private readonly object _pendingLock = new();
        private readonly PathfindingSettings _settings;
        private readonly GodotLocalAvoidanceSimulation _avoidance;
        private readonly bool _ownsMap;
        private readonly Queue<PendingEntry> _pendingQueue = new();
        private readonly Dictionary<int, PendingEntry> _pendingByIndex = new();
        private readonly Dictionary<int, CompletedEntry> _completed = new();
        private readonly Dictionary<int, ObstacleEntry> _obstacles = new();
        private readonly Dictionary<int, AreaVolumeEntry> _areas = new();
        private readonly List<PathWaypoint> _scratchWaypoints = new();
        private readonly Vector3[] _boxVerticesBuffer = new Vector3[BoxCornerCount];

        private uint _nextHandleGen = 1u;
        private int _nextHandleIdx;
        private uint _nextObstacleGen = 1u;
        private int _nextObstacleIdx;
        private uint _nextAreaGen = 1u;
        private int _nextAreaIdx;
        private uint _worldVersion = 1u;
        private int _dirtyCount;
        private bool _isTicking;
        private bool _disposed;

        private GodotPathfindingWorld(Rid navigationMap, PathfindingSettings? settings, bool ownsMap)
        {
            if (!navigationMap.IsValid)
            {
                throw new ArgumentException("Navigation map RID must be valid.", nameof(navigationMap));
            }

            NavigationMap = navigationMap;
            _ownsMap = ownsMap;
            _settings = (settings ?? new PathfindingSettings()).Clone();
            _settings.Validate();
            _avoidance = new GodotLocalAvoidanceSimulation(navigationMap, _settings.Avoidance);
        }

        /// <summary>接続先の Godot <see cref="NavigationServer3D"/> マップ RID。</summary>
        public Rid NavigationMap { get; }

        /// <summary>このワールドが <see cref="NavigationMap"/> の所有権を持つかどうか。</summary>
        public bool OwnsNavigationMap => _ownsMap;

        /// <summary><see cref="Dispose"/> 済みかどうか。</summary>
        public bool IsDisposed => Volatile.Read(ref _disposed);

        /// <summary><see cref="NavigationServer3D"/> マップの現在の同期イテレーション ID（0 は未同期）。</summary>
        public uint MapIterationId => IsDisposed ? 0u : NavigationServer3D.MapGetIterationId(NavigationMap);

        /// <inheritdoc />
        public uint WorldVersion => _worldVersion;

        /// <inheritdoc />
        public ILocalAvoidanceSimulation Avoidance => _avoidance;

        /// <inheritdoc />
        public int PendingRequestCount
        {
            get
            {
                lock (_pendingLock)
                {
                    return _pendingByIndex.Count;
                }
            }
        }

        /// <inheritdoc />
        public int ActiveChunkCount => _obstacles.Count + _areas.Count;

        /// <inheritdoc />
        public int AllocatedDynamicChunkCount => _obstacles.Count;

        /// <inheritdoc />
        public int DirtyChunkCount => _dirtyCount;

        /// <inheritdoc />
        public event Action<PathCompletedEventArgs>? PathCompleted;

        /// <inheritdoc />
        public event Action<PathInvalidatedEventArgs>? PathInvalidated;

        /// <inheritdoc />
        public event Action<uint>? VolumeUpdated;

        /// <summary>既存の <see cref="NavigationServer3D"/> マップへ接続するワールドを生成する。</summary>
        public static GodotPathfindingWorld FromNavigationMap(
            Rid navigationMap,
            PathfindingSettings? settings = null,
            bool ownsMap = false
        ) => new(navigationMap, settings, ownsMap);

        /// <summary>専用の <see cref="NavigationServer3D"/> マップを新規作成して所有するワールドを生成する。</summary>
        public static GodotPathfindingWorld CreateOwnedMap(PathfindingSettings? settings = null)
        {
            var mapRid = NavigationServer3D.MapCreate();
            if (!mapRid.IsValid)
            {
                throw new InvalidOperationException("Failed to create NavigationServer3D map.");
            }

            try
            {
                NavigationServer3D.MapSetActive(mapRid, true);
                return new GodotPathfindingWorld(mapRid, settings, ownsMap: true);
            }
            catch
            {
                ReleaseMapRidSafe(mapRid);
                throw;
            }
        }

        /// <summary>指定した <see cref="Node3D"/> が所属する <see cref="World3D.NavigationMap"/> へ接続するワールドを生成する。</summary>
        public static GodotPathfindingWorld FromNode3D(Node3D node, PathfindingSettings? settings = null)
        {
            ArgumentNullException.ThrowIfNull(node);
            ObjectDisposedException.ThrowIf(!GodotObject.IsInstanceValid(node) || node.IsQueuedForDeletion(), node);

            if (!node.IsInsideTree())
            {
                throw new InvalidOperationException("The specified Node3D must be inside the SceneTree.");
            }

            var world3D = node.GetWorld3D()
                ?? throw new InvalidOperationException("The specified Node3D is not associated with a World3D.");
            return new GodotPathfindingWorld(world3D.NavigationMap, settings, ownsMap: false);
        }

        /// <inheritdoc />
        public PathRequestHandle RequestPath(NavVec3 start, NavVec3 goal, in AgentProfile profile)
        {
            lock (_pendingLock)
            {
                ThrowIfDisposed();
                var idx = _nextHandleIdx++;
                var gen = NextGeneration(ref _nextHandleGen);
                var handle = new PathRequestHandle(idx, gen);
                var entry = new PendingEntry
                {
                    Handle = handle,
                    Start = start,
                    Goal = goal,
                    Profile = profile,
                };
                _pendingQueue.Enqueue(entry);
                _pendingByIndex[idx] = entry;
                return handle;
            }
        }

        /// <inheritdoc />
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

            var tcs = new TaskCompletionSource<PathQueryResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            PathRequestHandle handle;
            PendingEntry entry;

            lock (_pendingLock)
            {
                ThrowIfDisposed();
                var idx = _nextHandleIdx++;
                var gen = NextGeneration(ref _nextHandleGen);
                handle = new PathRequestHandle(idx, gen);
                entry = new PendingEntry
                {
                    World = this,
                    Handle = handle,
                    Start = start,
                    Goal = goal,
                    Profile = profile,
                    Tcs = tcs,
                };
                _pendingQueue.Enqueue(entry);
                _pendingByIndex[idx] = entry;
            }

            if (cancellationToken.CanBeCanceled)
            {
                var registration = cancellationToken.Register(
                    static (state, token) =>
                    {
                        var pending = (PendingEntry)state!;
                        pending.World!.CancelFromToken(pending.Handle, token);
                    },
                    entry
                );

                var shouldDisposeRegistration = false;
                lock (_pendingLock)
                {
                    if (
                        entry.IsCancelled
                        || _disposed
                        || !_pendingByIndex.TryGetValue(handle._index, out var current)
                        || !ReferenceEquals(current, entry)
                    )
                    {
                        shouldDisposeRegistration = true;
                    }
                    else
                    {
                        entry.CancellationRegistration = registration;
                    }
                }

                if (shouldDisposeRegistration)
                {
                    registration.Dispose();
                }
            }

            return new ValueTask<PathQueryResult>(tcs.Task);
        }

        /// <inheritdoc />
        public bool CancelRequest(PathRequestHandle handle)
        {
            ThrowIfDisposed();
            if (!handle.IsValid)
            {
                return false;
            }

            PendingEntry? cancelledEntry = null;
            CancellationTokenRegistration registration = default;
            var removedCompleted = false;

            lock (_pendingLock)
            {
                ThrowIfDisposed();
                if (
                    _pendingByIndex.TryGetValue(handle._index, out var entry)
                    && entry.Handle._generation == handle._generation
                )
                {
                    _pendingByIndex.Remove(handle._index);
                    entry.IsCancelled = true;
                    registration = entry.CancellationRegistration;
                    entry.CancellationRegistration = default;
                    cancelledEntry = entry;
                }
                else if (
                    _completed.TryGetValue(handle._index, out var completed)
                    && completed.Generation == handle._generation
                )
                {
                    _completed.Remove(handle._index);
                    removedCompleted = true;
                }
            }

            if (cancelledEntry is not null)
            {
                registration.Dispose();
                cancelledEntry.Tcs?.TrySetResult(PathQueryResult.EmptyCancelled);
                return true;
            }

            return removedCompleted;
        }

        /// <inheritdoc />
        public bool TryGetResult(PathRequestHandle handle, out PathResultView result)
        {
            ThrowIfDisposed();
            if (handle.IsValid)
            {
                lock (_pendingLock)
                {
                    ThrowIfDisposed();
                    if (_completed.TryGetValue(handle._index, out var entry) && entry.Generation == handle._generation)
                    {
                        result = new PathResultView(entry.Status, entry.Waypoints);
                        return true;
                    }
                }
            }

            result = default;
            return false;
        }

        /// <inheritdoc />
        public void ReleaseHandle(PathRequestHandle handle)
        {
            if (IsDisposed || !handle.IsValid)
            {
                return;
            }

            lock (_pendingLock)
            {
                if (_disposed)
                {
                    return;
                }

                if (_completed.TryGetValue(handle._index, out var entry) && entry.Generation == handle._generation)
                {
                    _completed.Remove(handle._index);
                }
            }
        }

        /// <inheritdoc />
        public PathStatus FindPathImmediate(
            NavVec3 start,
            NavVec3 goal,
            in AgentProfile profile,
            List<PathWaypoint> destination
        )
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(destination);
            destination.Clear();

            if (!IsFinite(start) || !IsFinite(goal) || profile.AreaMask == 0u)
            {
                return PathStatus.Unreachable;
            }

            var originVec = start.ToGodotVector3();
            var goalVec = goal.ToGodotVector3();
            var optimize = profile.Smoothing != PathSmoothingMode.None;

            var rawPath = NavigationServer3D.MapGetPath(NavigationMap, originVec, goalVec, optimize, profile.AreaMask);

            if (rawPath.Length == 0)
            {
                return PathStatus.Unreachable;
            }

            var maxWaypoints = _settings.MaxWaypointsPerPath;
            var truncated = rawPath.Length > maxWaypoints;
            var count = truncated ? maxWaypoints : rawPath.Length;
            destination.EnsureCapacity(count);

            for (var i = 0; i < count; i++)
            {
                destination.Add(new PathWaypoint(rawPath[i].ToNavVec3(), NavVec3.Up, areaId: 0));
            }

            if (truncated)
            {
                return PathStatus.Partial;
            }

            var lastPoint = rawPath[rawPath.Length - 1];
            var reachTolerance = MathF.Min(
                MathF.Max(MinGoalReachTolerance, profile.Radius * GoalReachRadiusMultiplier),
                MaxGoalReachTolerance
            );
            var dx = lastPoint.X - goalVec.X;
            var dz = lastPoint.Z - goalVec.Z;
            var dy = MathF.Abs(lastPoint.Y - goalVec.Y);
            var verticalTolerance = MathF.Max(reachTolerance, profile.Height);

            return (dx * dx) + (dz * dz) <= reachTolerance * reachTolerance && dy <= verticalTolerance
                ? PathStatus.Complete
                : PathStatus.Partial;
        }

        /// <inheritdoc />
        public ObstacleHandle AddObstacle(in ObstacleDescriptor descriptor)
        {
            ThrowIfDisposed();
            var idx = _nextObstacleIdx++;
            var gen = NextGeneration(ref _nextObstacleGen);
            var obstacleRid = NavigationServer3D.ObstacleCreate();
            if (!obstacleRid.IsValid)
            {
                throw new InvalidOperationException("Failed to create NavigationServer3D obstacle.");
            }

            try
            {
                NavigationServer3D.ObstacleSetMap(obstacleRid, NavigationMap);
                ApplyObstacleToServer(obstacleRid, in descriptor);
                _obstacles[idx] = new ObstacleEntry
                {
                    Generation = gen,
                    ObstacleRid = obstacleRid,
                    Descriptor = descriptor,
                };
            }
            catch
            {
                ReleaseObstacleRidSafe(obstacleRid);
                throw;
            }

            _dirtyCount++;
            return new ObstacleHandle(idx, gen);
        }

        /// <inheritdoc />
        public void UpdateObstacle(ObstacleHandle handle, in ObstacleDescriptor descriptor)
        {
            ThrowIfDisposed();
            if (
                handle.IsValid
                && _obstacles.TryGetValue(handle._index, out var entry)
                && entry.Generation == handle._generation
            )
            {
                entry.Descriptor = descriptor;
                ApplyObstacleToServer(entry.ObstacleRid, in descriptor);
                _dirtyCount++;
            }
        }

        /// <inheritdoc />
        public void RemoveObstacle(ObstacleHandle handle)
        {
            ThrowIfDisposed();
            if (
                handle.IsValid
                && _obstacles.TryGetValue(handle._index, out var entry)
                && entry.Generation == handle._generation
            )
            {
                _obstacles.Remove(handle._index);
                ReleaseObstacleRidSafe(entry.ObstacleRid);
                _dirtyCount++;
            }
        }

        /// <inheritdoc />
        public AreaVolumeHandle AddAreaVolume(in AreaVolumeDescriptor descriptor)
        {
            ThrowIfDisposed();
            var idx = _nextAreaIdx++;
            var gen = NextGeneration(ref _nextAreaGen);
            _areas[idx] = new AreaVolumeEntry { Generation = gen, Descriptor = descriptor };
            _dirtyCount++;
            return new AreaVolumeHandle(idx, gen);
        }

        /// <inheritdoc />
        public void UpdateAreaVolume(AreaVolumeHandle handle, in AreaVolumeDescriptor descriptor)
        {
            ThrowIfDisposed();
            if (
                handle.IsValid
                && _areas.TryGetValue(handle._index, out var entry)
                && entry.Generation == handle._generation
            )
            {
                entry.Descriptor = descriptor;
                _dirtyCount++;
            }
        }

        /// <inheritdoc />
        public void RemoveAreaVolume(AreaVolumeHandle handle)
        {
            ThrowIfDisposed();
            if (
                handle.IsValid
                && _areas.TryGetValue(handle._index, out var entry)
                && entry.Generation == handle._generation
            )
            {
                _areas.Remove(handle._index);
                _dirtyCount++;
            }
        }

        /// <inheritdoc />
        public void MarkRegionDirty(NavBounds worldBounds)
        {
            ThrowIfDisposed();
            _dirtyCount++;
        }

        /// <inheritdoc />
        public void StepAvoidance(float deltaTime)
        {
            ThrowIfDisposed();
            _avoidance.Step(deltaTime);
        }

        /// <inheritdoc />
        public void Tick()
        {
            ThrowIfDisposed();

            if (_isTicking)
            {
                return;
            }

            _isTicking = true;
            try
            {
                if (_dirtyCount > 0)
                {
                    _dirtyCount = 0;
                    _worldVersion++;
                    var currentVersion = _worldVersion;
                    VolumeUpdated?.Invoke(currentVersion);

                    if (IsDisposed)
                    {
                        return;
                    }

                    var invalidatedHandler = PathInvalidated;
                    if (invalidatedHandler is not null)
                    {
                        PathRequestHandle[]? snapshot = null;
                        lock (_pendingLock)
                        {
                            if (!_disposed && _completed.Count > 0)
                            {
                                snapshot = new PathRequestHandle[_completed.Count];
                                var idx = 0;
                                foreach (var kv in _completed)
                                {
                                    snapshot[idx++] = new PathRequestHandle(kv.Key, kv.Value.Generation);
                                }
                            }
                        }

                        if (snapshot is not null)
                        {
                            for (var i = 0; i < snapshot.Length; i++)
                            {
                                if (IsDisposed)
                                {
                                    return;
                                }

                                invalidatedHandler.Invoke(new PathInvalidatedEventArgs(snapshot[i], currentVersion));
                            }
                        }
                    }
                }

                var budget = _settings.MaxQueriesPerFrame;
                var processed = 0;
                while (processed < budget && !IsDisposed)
                {
                    PendingEntry? entry = null;
                    CancellationTokenRegistration registration = default;

                    lock (_pendingLock)
                    {
                        if (_disposed)
                        {
                            break;
                        }

                        while (_pendingQueue.Count > 0)
                        {
                            var candidate = _pendingQueue.Dequeue();
                            if (candidate.IsCancelled)
                            {
                                continue;
                            }

                            _pendingByIndex.Remove(candidate.Handle._index);
                            registration = candidate.CancellationRegistration;
                            candidate.CancellationRegistration = default;
                            entry = candidate;
                            break;
                        }
                    }

                    if (entry is null)
                    {
                        break;
                    }

                    registration.Dispose();

                    PathStatus status;
                    try
                    {
                        _scratchWaypoints.Clear();
                        status = FindPathImmediate(entry.Start, entry.Goal, in entry.Profile, _scratchWaypoints);
                    }
                    catch (ObjectDisposedException)
                    {
                        entry.Tcs?.TrySetResult(PathQueryResult.EmptyCancelled);
                        return;
                    }

                    var array = _scratchWaypoints.Count > 0 ? _scratchWaypoints.ToArray() : Array.Empty<PathWaypoint>();

                    if (entry.Tcs is not null)
                    {
                        entry.Tcs.TrySetResult(new PathQueryResult(status, array));
                    }
                    else
                    {
                        lock (_pendingLock)
                        {
                            if (_disposed)
                            {
                                return;
                            }

                            _completed[entry.Handle._index] = new CompletedEntry(
                                entry.Handle._generation,
                                status,
                                array
                            );
                        }

                        PathCompleted?.Invoke(new PathCompletedEventArgs(entry.Handle, status, array.Length));
                    }

                    processed++;
                }
            }
            finally
            {
                _isTicking = false;
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            List<PendingEntry>? remaining = null;

            lock (_pendingLock)
            {
                if (_disposed)
                {
                    return;
                }

                Volatile.Write(ref _disposed, true);
                if (_pendingByIndex.Count > 0)
                {
                    remaining = new List<PendingEntry>(_pendingByIndex.Count);
                    foreach (var entry in _pendingByIndex.Values)
                    {
                        entry.IsCancelled = true;
                        remaining.Add(entry);
                    }
                }

                _pendingQueue.Clear();
                _pendingByIndex.Clear();
                _completed.Clear();
            }

            if (remaining is not null)
            {
                for (var i = 0; i < remaining.Count; i++)
                {
                    var entry = remaining[i];
                    var reg = entry.CancellationRegistration;
                    entry.CancellationRegistration = default;
                    reg.Dispose();
                    entry.Tcs?.TrySetResult(PathQueryResult.EmptyCancelled);
                }
            }

            _scratchWaypoints.Clear();

            foreach (var obstacle in _obstacles.Values)
            {
                ReleaseObstacleRidSafe(obstacle.ObstacleRid);
            }

            _obstacles.Clear();
            _areas.Clear();

            try
            {
                _avoidance.Dispose();
            }
            catch (Exception ex)
            {
                GD.PushError($"[UnityKits.Pathfinding.Godot] Failed to dispose avoidance simulation: {ex}");
            }

            if (_ownsMap)
            {
                ReleaseMapRidSafe(NavigationMap);
            }
        }

        private void CancelFromToken(PathRequestHandle handle, CancellationToken cancellationToken)
        {
            PendingEntry? cancelledEntry = null;
            CancellationTokenRegistration registration = default;

            lock (_pendingLock)
            {
                if (_disposed)
                {
                    return;
                }

                if (
                    _pendingByIndex.TryGetValue(handle._index, out var entry)
                    && entry.Handle._generation == handle._generation
                )
                {
                    _pendingByIndex.Remove(handle._index);
                    entry.IsCancelled = true;
                    registration = entry.CancellationRegistration;
                    entry.CancellationRegistration = default;
                    cancelledEntry = entry;
                }
            }

            if (cancelledEntry is not null)
            {
                registration.Dispose();
                cancelledEntry.Tcs?.TrySetCanceled(cancellationToken);
            }
        }

        private void ApplyObstacleToServer(Rid obstacleRid, in ObstacleDescriptor descriptor)
        {
            NavigationServer3D.ObstacleSetAvoidanceEnabled(obstacleRid, descriptor.IsBlocking);
            NavigationServer3D.ObstacleSetAvoidanceLayers(obstacleRid, AvoidanceAgentDescriptor.AllLayersMask);

            switch (descriptor.Shape)
            {
                case ObstacleShape.Sphere:
                {
                    var basePos = new Vector3(
                        descriptor.Center.X,
                        descriptor.Center.Y - descriptor.Radius,
                        descriptor.Center.Z
                    );
                    NavigationServer3D.ObstacleSetPosition(obstacleRid, basePos);
                    NavigationServer3D.ObstacleSetRadius(obstacleRid, descriptor.Radius);
                    NavigationServer3D.ObstacleSetHeight(obstacleRid, descriptor.Radius * 2f);
                    NavigationServer3D.ObstacleSetVertices(obstacleRid, Array.Empty<Vector3>());
                    break;
                }

                case ObstacleShape.Capsule:
                {
                    var effectiveHeight = MathF.Max(descriptor.Height, descriptor.Radius * 2f);
                    var basePos = new Vector3(
                        descriptor.Center.X,
                        descriptor.Center.Y - (effectiveHeight * 0.5f),
                        descriptor.Center.Z
                    );
                    NavigationServer3D.ObstacleSetPosition(obstacleRid, basePos);
                    NavigationServer3D.ObstacleSetRadius(obstacleRid, descriptor.Radius);
                    NavigationServer3D.ObstacleSetHeight(obstacleRid, effectiveHeight);
                    NavigationServer3D.ObstacleSetVertices(obstacleRid, Array.Empty<Vector3>());
                    break;
                }

                default:
                {
                    var half = descriptor.HalfExtents;
                    var basePos = new Vector3(descriptor.Center.X, descriptor.Center.Y - half.Y, descriptor.Center.Z);
                    NavigationServer3D.ObstacleSetPosition(obstacleRid, basePos);
                    NavigationServer3D.ObstacleSetRadius(obstacleRid, 0f);
                    NavigationServer3D.ObstacleSetHeight(obstacleRid, half.Y * 2f);

                    var c0 = descriptor.Rotation.Rotate(new NavVec3(-half.X, 0f, -half.Z));
                    var c1 = descriptor.Rotation.Rotate(new NavVec3(half.X, 0f, -half.Z));
                    var c2 = descriptor.Rotation.Rotate(new NavVec3(half.X, 0f, half.Z));
                    var c3 = descriptor.Rotation.Rotate(new NavVec3(-half.X, 0f, half.Z));
                    var cross = ((c1.X - c0.X) * (c2.Z - c0.Z)) - ((c1.Z - c0.Z) * (c2.X - c0.X));

                    if (MathF.Abs(cross) < BoxProjectionAreaEpsilon)
                    {
                        var minX = float.PositiveInfinity;
                        var maxX = float.NegativeInfinity;
                        var minZ = float.PositiveInfinity;
                        var maxZ = float.NegativeInfinity;
                        for (var mask = 0; mask < 8; mask++)
                        {
                            var corner = descriptor.Rotation.Rotate(
                                new NavVec3(
                                    (mask & 1) == 0 ? -half.X : half.X,
                                    (mask & 2) == 0 ? -half.Y : half.Y,
                                    (mask & 4) == 0 ? -half.Z : half.Z
                                )
                            );
                            if (corner.X < minX)
                                minX = corner.X;
                            if (corner.X > maxX)
                                maxX = corner.X;
                            if (corner.Z < minZ)
                                minZ = corner.Z;
                            if (corner.Z > maxZ)
                                maxZ = corner.Z;
                        }

                        _boxVerticesBuffer[0] = new Vector3(minX, 0f, minZ);
                        _boxVerticesBuffer[1] = new Vector3(maxX, 0f, minZ);
                        _boxVerticesBuffer[2] = new Vector3(maxX, 0f, maxZ);
                        _boxVerticesBuffer[3] = new Vector3(minX, 0f, maxZ);
                    }
                    else if (cross > 0f)
                    {
                        _boxVerticesBuffer[0] = new Vector3(c0.X, 0f, c0.Z);
                        _boxVerticesBuffer[1] = new Vector3(c1.X, 0f, c1.Z);
                        _boxVerticesBuffer[2] = new Vector3(c2.X, 0f, c2.Z);
                        _boxVerticesBuffer[3] = new Vector3(c3.X, 0f, c3.Z);
                    }
                    else
                    {
                        _boxVerticesBuffer[0] = new Vector3(c0.X, 0f, c0.Z);
                        _boxVerticesBuffer[1] = new Vector3(c3.X, 0f, c3.Z);
                        _boxVerticesBuffer[2] = new Vector3(c2.X, 0f, c2.Z);
                        _boxVerticesBuffer[3] = new Vector3(c1.X, 0f, c1.Z);
                    }

                    NavigationServer3D.ObstacleSetVertices(obstacleRid, _boxVerticesBuffer);
                    break;
                }
            }
        }

        private static void ReleaseObstacleRidSafe(Rid obstacleRid)
        {
            if (!obstacleRid.IsValid)
            {
                return;
            }

            try
            {
                NavigationServer3D.ObstacleSetMap(obstacleRid, default);
                NavigationServer3D.FreeRid(obstacleRid);
            }
            catch (Exception ex)
            {
                GD.PushError($"[UnityKits.Pathfinding.Godot] Failed to release obstacle RID: {ex}");
            }
        }

        private static void ReleaseMapRidSafe(Rid mapRid)
        {
            if (!mapRid.IsValid)
            {
                return;
            }

            try
            {
                NavigationServer3D.FreeRid(mapRid);
            }
            catch (Exception ex)
            {
                GD.PushError($"[UnityKits.Pathfinding.Godot] Failed to release navigation map RID: {ex}");
            }
        }

        private static bool IsFinite(NavVec3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

        private static uint NextGeneration(ref uint counter)
        {
            var next = counter++;
            if (next == 0u)
            {
                next = counter++;
            }

            return next;
        }

        private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(IsDisposed, this);
    }
}
