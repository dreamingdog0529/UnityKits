using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Pathfinding
{
    public interface IFlowField : IDisposable
    {
        NavVec3 GoalWorld { get; }
        LocomotionMode Mode { get; }
        int CoveredVoxelCount { get; }
        bool TrySampleDirection(NavVec3 worldPosition, out NavVec3 direction);
        bool TrySampleCost(NavVec3 worldPosition, out float cost);
    }

    public interface ILocalAvoidanceSimulation : IDisposable
    {
        AvoidanceSettings Settings { get; }
        int ActiveAgentCount { get; }
        int SlotCount { get; }
        NavVec3 FocusPosition { get; set; }
        bool HasFocusPosition { get; set; }

        AvoidanceAgentHandle AddAgent(in AvoidanceAgentDescriptor descriptor);
        bool RemoveAgent(AvoidanceAgentHandle handle);
        bool UpdateAgentState(
            AvoidanceAgentHandle handle,
            NavVec3 position,
            NavVec3 currentVelocity,
            NavVec3 preferredVelocity,
            NavVec3 surfaceNormal = default
        );
        bool UpdateAgentDescriptor(AvoidanceAgentHandle handle, in AvoidanceAgentDescriptor descriptor);
        bool TryGetSafeVelocity(AvoidanceAgentHandle handle, out NavVec3 safeVelocity);
        void Step(float deltaTime);
    }

    public interface IAreaCostModifier
    {
        float EvaluateCostMultiplier(NavVec3 worldPosition, byte baseAreaId, in AgentProfile profile);
    }

    public interface IPathfindingWorld : IDisposable
    {
        uint WorldVersion { get; }
        ILocalAvoidanceSimulation Avoidance { get; }
        int PendingRequestCount { get; }
        int ActiveChunkCount { get; }
        int AllocatedDynamicChunkCount { get; }
        int DirtyChunkCount { get; }

        event Action<PathCompletedEventArgs>? PathCompleted;
        event Action<PathInvalidatedEventArgs>? PathInvalidated;
        event Action<uint>? VolumeUpdated;

        PathRequestHandle RequestPath(NavVec3 start, NavVec3 goal, in AgentProfile profile);
        ValueTask<PathQueryResult> FindPathAsync(
            NavVec3 start,
            NavVec3 goal,
            in AgentProfile profile,
            CancellationToken cancellationToken = default
        );
        bool CancelRequest(PathRequestHandle handle);
        bool TryGetResult(PathRequestHandle handle, out PathResultView result);
        void ReleaseHandle(PathRequestHandle handle);
        PathStatus FindPathImmediate(
            NavVec3 start,
            NavVec3 goal,
            in AgentProfile profile,
            List<PathWaypoint> destination
        );
        IFlowField CreateFlowField(NavVec3 goal, in AgentProfile profile, int maxRangeVoxels = 24);

        ObstacleHandle AddObstacle(in ObstacleDescriptor descriptor);
        void UpdateObstacle(ObstacleHandle handle, in ObstacleDescriptor descriptor);
        void RemoveObstacle(ObstacleHandle handle);

        AreaVolumeHandle AddAreaVolume(in AreaVolumeDescriptor descriptor);
        void UpdateAreaVolume(AreaVolumeHandle handle, in AreaVolumeDescriptor descriptor);
        void RemoveAreaVolume(AreaVolumeHandle handle);

        void MarkRegionDirty(NavBounds worldBounds);
        void StepAvoidance(float deltaTime);
        void Tick();
    }

    public readonly struct PathQueryBuilder
    {
        private readonly IPathfindingWorld _world;
        private readonly NavVec3 _start;
        private readonly NavVec3 _goal;
        private readonly AgentProfile _profile;

        internal PathQueryBuilder(IPathfindingWorld world, NavVec3 start, NavVec3 goal, in AgentProfile profile)
        {
            _world = world;
            _start = start;
            _goal = goal;
            _profile = profile;
        }

        public PathQueryBuilder WithProfile(in AgentProfile profile) => new(_world, _start, _goal, in profile);

        public PathQueryBuilder WithAreaCost(byte areaId, float costMultiplier) =>
            new(_world, _start, _goal, _profile.WithAreaCost(areaId, costMultiplier));

        public PathQueryBuilder WithAreaAllowed(byte areaId, bool allowed) =>
            new(_world, _start, _goal, _profile.WithAreaAllowed(areaId, allowed));

        public PathQueryBuilder WithSmoothing(PathSmoothingMode smoothing) =>
            new(_world, _start, _goal, _profile.WithSmoothing(smoothing));

        public PathRequestHandle Request() => _world.RequestPath(_start, _goal, in _profile);

        public ValueTask<PathQueryResult> FindAsync(CancellationToken cancellationToken = default) =>
            _world.FindPathAsync(_start, _goal, in _profile, cancellationToken);

        public PathStatus FindImmediate(List<PathWaypoint> destination) =>
            _world.FindPathImmediate(_start, _goal, in _profile, destination);
    }

    public static class PathfindingWorldExtensions
    {
        public static PathQueryBuilder Query(this IPathfindingWorld world, NavVec3 start, NavVec3 goal)
        {
            if (world is null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            return new PathQueryBuilder(world, start, goal, AgentProfile.Ground());
        }

        public static PathQueryBuilder Query(
            this IPathfindingWorld world,
            NavVec3 start,
            NavVec3 goal,
            in AgentProfile profile
        )
        {
            if (world is null)
            {
                throw new ArgumentNullException(nameof(world));
            }

            return new PathQueryBuilder(world, start, goal, in profile);
        }
    }
}
