#if UNITYKITS_PATHFINDING_MOVEMENT_DOTS && UNITYKITS_PATHFINDING_ENTITIES && UNITYKITS_PATHFINDING_PHYSICS
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Physics.Systems;
using Unity.Transforms;
using UnityKits.Movement;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Movement.Entities
{
    [InternalBufferCapacity(16)]
    public struct PathWaypointElement : IBufferElementData
    {
        public PathWaypoint Value;
    }

    public struct PathFollowerAgent : IComponentData
    {
        public const byte FlagIsNavigating = 1 << 0;
        public const byte FlagAvoidanceEnabled = 1 << 1;
        public const byte FlagNeedsRepath = 1 << 2;

        public int WaypointIndex;
        public float StoppingDistance;
        public float WaypointReachDistance;
        public float OffPathDistance;
        public float TimeHorizon;
        public float NeighborDistance;
        public int MaxNeighbors;
        public uint LayerMask;
        public byte AvoidancePriority;
        public byte Flags;

        public bool IsNavigating
        {
            get => (Flags & FlagIsNavigating) != 0;
            set => Flags = value ? (byte)(Flags | FlagIsNavigating) : (byte)(Flags & ~FlagIsNavigating);
        }

        public bool AvoidanceEnabled
        {
            get => (Flags & FlagAvoidanceEnabled) != 0;
            set => Flags = value ? (byte)(Flags | FlagAvoidanceEnabled) : (byte)(Flags & ~FlagAvoidanceEnabled);
        }

        public bool NeedsRepath
        {
            get => (Flags & FlagNeedsRepath) != 0;
            set => Flags = value ? (byte)(Flags | FlagNeedsRepath) : (byte)(Flags & ~FlagNeedsRepath);
        }

        public static PathFollowerAgent CreateDefault() =>
            new()
            {
                WaypointIndex = 0,
                StoppingDistance = 0.35f,
                WaypointReachDistance = 0.45f,
                OffPathDistance = 1.5f,
                TimeHorizon = 1.5f,
                NeighborDistance = 4.0f,
                MaxNeighbors = 12,
                LayerMask = AvoidanceAgentDescriptor.AllLayersMask,
                AvoidancePriority = AvoidanceAgentDescriptor.DefaultPriority,
                Flags = FlagAvoidanceEnabled,
            };
    }

    public struct PathAvoidanceOutput : IComponentData
    {
        public float3 PreferredVelocity;
        public float3 SafeVelocity;
        public float3 SurfaceNormal;
        public float RemainingDistance;
    }

    [UpdateInGroup(typeof(BeforePhysicsSystemGroup))]
    public partial class PathfindingMovementSystemGroup : ComponentSystemGroup { }

    [UpdateInGroup(typeof(PathfindingMovementSystemGroup))]
    [BurstCompile]
    public partial struct PathFollowPreferredVelocitySystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var job = new ComputePreferredVelocityJob();
            job.ScheduleParallel();
        }

        [BurstCompile]
        [WithAll(typeof(Simulate))]
        private partial struct ComputePreferredVelocityJob : IJobEntity
        {
            public void Execute(
                in LocalTransform transform,
                in MotorConfig config,
                ref PathFollowerAgent follower,
                ref PathAvoidanceOutput output,
                in DynamicBuffer<PathWaypointElement> waypoints
            )
            {
                if (!follower.IsNavigating || waypoints.Length == 0 || !config.Settings.IsCreated)
                {
                    output.PreferredVelocity = float3.zero;
                    output.RemainingDistance = 0f;
                    return;
                }

                var maxSpeed = math.max(0.01f, config.Settings.Value.Locomotion.MaxSpeed);
                var pos = transform.Position;

                while (follower.WaypointIndex < waypoints.Length)
                {
                    var wp = waypoints[follower.WaypointIndex].Value;
                    var delta = wp.Position.ToFloat3() - pos;
                    var planar = new float3(delta.x, 0f, delta.z);
                    var dist = math.length(planar);
                    var isLast = follower.WaypointIndex == waypoints.Length - 1;
                    var reach = isLast ? follower.StoppingDistance : follower.WaypointReachDistance;

                    if (dist <= reach)
                    {
                        output.SurfaceNormal = wp.SurfaceNormal.ToFloat3();
                        follower.WaypointIndex++;
                        continue;
                    }

                    if (follower.OffPathDistance > 0f && follower.WaypointIndex > 0)
                    {
                        var segStart = waypoints[follower.WaypointIndex - 1].Value.Position.ToFloat3();
                        var seg = wp.Position.ToFloat3() - segStart;
                        seg.y = 0f;
                        var segLenSq = math.lengthsq(seg);
                        if (segLenSq > 1e-4f)
                        {
                            var t = math.saturate(
                                math.dot(new float3(pos.x - segStart.x, 0f, pos.z - segStart.z), seg) / segLenSq
                            );
                            var closest = segStart + seg * t;
                            var offDist = math.length(new float3(pos.x - closest.x, 0f, pos.z - closest.z));
                            if (offDist > follower.OffPathDistance)
                            {
                                follower.NeedsRepath = true;
                            }
                        }
                    }

                    var speed = maxSpeed;
                    if (isLast && dist < reach * 2f)
                    {
                        speed = maxSpeed * math.saturate(dist / math.max(0.05f, reach * 2f));
                    }

                    output.SurfaceNormal = wp.SurfaceNormal.ToFloat3();
                    output.PreferredVelocity = (planar / dist) * speed;
                    output.RemainingDistance = ComputeRemainingDistance(pos, follower.WaypointIndex, in waypoints);
                    return;
                }

                output.PreferredVelocity = float3.zero;
                output.RemainingDistance = 0f;
                follower.IsNavigating = false;
            }

            private static float ComputeRemainingDistance(
                float3 pos,
                int startIndex,
                in DynamicBuffer<PathWaypointElement> waypoints
            )
            {
                if (startIndex >= waypoints.Length)
                {
                    return 0f;
                }

                var total = math.length(
                    new float2(
                        waypoints[startIndex].Value.Position.X - pos.x,
                        waypoints[startIndex].Value.Position.Z - pos.z
                    )
                );
                for (var i = startIndex; i < waypoints.Length - 1; i++)
                {
                    var a = waypoints[i].Value.Position;
                    var b = waypoints[i + 1].Value.Position;
                    total += math.length(new float2(b.X - a.X, b.Z - a.Z));
                }

                return total;
            }
        }
    }

    [UpdateInGroup(typeof(PathfindingMovementSystemGroup))]
    [UpdateAfter(typeof(PathFollowPreferredVelocitySystem))]
    [BurstCompile]
    public partial struct PathLocalAvoidanceDotsSystem : ISystem
    {
        private EntityQuery _agentQuery;
        private NativeList<AvoidanceAgentState> _states;
        private NativeList<float3> _safeVelocities;
        private NativeArray<SpatialEntry> _spatialEntries;
        private NativeArray<AvoidanceAgentState> _reordered;
        private NativeArray<int> _sortedToOriginal;
        private NativeParallelHashMap<ulong, int2> _cellRanges;
        private NativeParallelHashMap<int3, ChunkSlot> _dummyChunkMap;
        private NativeArray<VoxelCell> _dummyVoxels;
        private int _frameIndex;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _agentQuery = SystemAPI
                .QueryBuilder()
                .WithAll<
                    Simulate,
                    LocalTransform,
                    MotorGameplayState,
                    MotorConfig,
                    PathFollowerAgent,
                    PathAvoidanceOutput
                >()
                .Build();
            state.RequireForUpdate(_agentQuery);

            const int initialCap = 256;
            _states = new NativeList<AvoidanceAgentState>(initialCap, Allocator.Persistent);
            _safeVelocities = new NativeList<float3>(initialCap, Allocator.Persistent);
            _spatialEntries = new NativeArray<SpatialEntry>(initialCap, Allocator.Persistent);
            _reordered = new NativeArray<AvoidanceAgentState>(initialCap, Allocator.Persistent);
            _sortedToOriginal = new NativeArray<int>(initialCap, Allocator.Persistent);
            _cellRanges = new NativeParallelHashMap<ulong, int2>(
                math.ceilpow2(math.max(16, initialCap * 2)),
                Allocator.Persistent
            );
            _dummyChunkMap = new NativeParallelHashMap<int3, ChunkSlot>(1, Allocator.Persistent);
            _dummyVoxels = new NativeArray<VoxelCell>(1, Allocator.Persistent);
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
            if (_states.IsCreated)
            {
                _states.Dispose();
            }

            if (_safeVelocities.IsCreated)
            {
                _safeVelocities.Dispose();
            }

            if (_spatialEntries.IsCreated)
            {
                _spatialEntries.Dispose();
            }

            if (_reordered.IsCreated)
            {
                _reordered.Dispose();
            }

            if (_sortedToOriginal.IsCreated)
            {
                _sortedToOriginal.Dispose();
            }

            if (_cellRanges.IsCreated)
            {
                _cellRanges.Dispose();
            }

            if (_dummyChunkMap.IsCreated)
            {
                _dummyChunkMap.Dispose();
            }

            if (_dummyVoxels.IsCreated)
            {
                _dummyVoxels.Dispose();
            }
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var count = _agentQuery.CalculateEntityCount();
            if (count == 0)
            {
                return;
            }

            EnsureCapacity(count);
            _states.ResizeUninitialized(count);
            _safeVelocities.ResizeUninitialized(count);

            var idx = 0;
            foreach (
                var (transform, motorState, config, follower, output) in SystemAPI
                    .Query<
                        RefRO<LocalTransform>,
                        RefRO<MotorGameplayState>,
                        RefRO<MotorConfig>,
                        RefRO<PathFollowerAgent>,
                        RefRO<PathAvoidanceOutput>
                    >()
                    .WithAll<Simulate>()
            )
            {
                var hasSettings = config.ValueRO.Settings.IsCreated;
                var radius = hasSettings ? math.max(0.05f, config.ValueRO.Settings.Value.Radius) : 0.35f;
                var height = hasSettings ? math.max(0.1f, config.ValueRO.Settings.Value.Height) : 1.8f;
                var maxSpeed = hasSettings ? math.max(0f, config.ValueRO.Settings.Value.Locomotion.MaxSpeed) : 0f;
                _states[idx] = new AvoidanceAgentState
                {
                    Position = transform.ValueRO.Position,
                    CurrentVelocity = motorState.ValueRO.Velocity,
                    PreferredVelocity = output.ValueRO.PreferredVelocity,
                    SurfaceNormal =
                        math.lengthsq(output.ValueRO.SurfaceNormal) > 1e-4f
                            ? output.ValueRO.SurfaceNormal
                            : new float3(0f, 1f, 0f),
                    Radius = radius,
                    Height = height,
                    MaxSpeed = maxSpeed,
                    TimeHorizon = math.max(0.1f, follower.ValueRO.TimeHorizon),
                    NeighborDistance = math.max(radius * 2f, follower.ValueRO.NeighborDistance),
                    MaxNeighbors = math.clamp(follower.ValueRO.MaxNeighbors, 1, 16),
                    LayerMask = follower.ValueRO.LayerMask,
                    AreaMask = AgentProfile.AllAreasMask,
                    Priority = follower.ValueRO.AvoidancePriority,
                    Mode = LocomotionMode.Ground,
                    Quality =
                        hasSettings && follower.ValueRO.AvoidanceEnabled
                            ? AvoidanceQuality.FullOrca
                            : AvoidanceQuality.Disabled,
                    Active = hasSettings ? (byte)1 : (byte)0,
                };
                _safeVelocities[idx] = hasSettings ? output.ValueRO.SafeVelocity : float3.zero;
                idx++;
            }

            const float cellSize = 2.0f;
            const float invCellSize = 1f / cellSize;
            var dt = math.max(1e-4f, SystemAPI.Time.DeltaTime);

            var entriesSlice = _spatialEntries.GetSubArray(0, count);
            var reorderedSlice = _reordered.GetSubArray(0, count);
            var sortedToOrigSlice = _sortedToOriginal.GetSubArray(0, count);

            var sortJob = entriesSlice.SortJob();
            var hashJob = new ComputeSpatialHashJob
            {
                Agents = _states.AsArray(),
                InvCellSize = invCellSize,
                Entries = entriesSlice,
            };
            var hashHandle = hashJob.Schedule(count, 64, state.Dependency);
            var sortHandle = sortJob.Schedule(hashHandle);

            var gridJob = new BuildSpatialGridJob
            {
                SortedEntries = entriesSlice,
                Agents = _states.AsArray(),
                CellRanges = _cellRanges,
                ReorderedAgents = reorderedSlice,
                SortedToOriginal = sortedToOrigSlice,
            };
            var gridHandle = gridJob.Schedule(sortHandle);

            var dummyVolume = new VoxelVolumeReadOnly
            {
                ChunkMap = _dummyChunkMap.AsReadOnly(),
                DynamicVoxels = _dummyVoxels,
                VoxelSize = 0.5f,
                InvVoxelSize = 2f,
                Origin = float3.zero,
                MinChunk = int3.zero,
                MaxChunk = int3.zero,
            };

            const float defaultStaticObstacleTimeHorizon = 0.6f;
            const float defaultPriorityWeightScale = 0.5f;
            const float defaultVelocitySmoothing = 0.25f;

            var solveJob = new SolveAvoidanceJob
            {
                Agents = _states.AsArray(),
                ReorderedAgents = reorderedSlice,
                SortedToOriginal = sortedToOrigSlice,
                CellRanges = _cellRanges.AsReadOnly(),
                Volume = dummyVolume,
                HasVolume = 0,
                EnableStaticBoundaryConstraints = 1,
                DeltaTime = dt,
                InvCellSize = invCellSize,
                StaticObstacleTimeHorizon = defaultStaticObstacleTimeHorizon,
                PriorityWeightScale = defaultPriorityWeightScale,
                VelocitySmoothing = defaultVelocitySmoothing,
                HasFocusPosition = 0,
                FocusPosition = float3.zero,
                LodTimeSliceDistSq = 0f,
                LodSeparationDistSq = 0f,
                TimeSliceInterval = 1,
                FrameIndex = _frameIndex++,
                OutputVelocities = _safeVelocities.AsArray(),
            };

            var solveHandle = solveJob.Schedule(count, 32, gridHandle);
            solveHandle.Complete();
            gridHandle.Complete();
            sortHandle.Complete();
            hashHandle.Complete();

            var writeIdx = 0;
            foreach (
                var output in SystemAPI
                    .Query<RefRW<PathAvoidanceOutput>>()
                    .WithAll<Simulate, LocalTransform, MotorGameplayState>()
                    .WithAll<MotorConfig, PathFollowerAgent>()
            )
            {
                output.ValueRW.SafeVelocity = _safeVelocities[writeIdx++];
            }

            state.Dependency = default;
        }

        private void EnsureCapacity(int required)
        {
            var requiredCellCapacity = math.ceilpow2(math.max(16, required * 2));
            if (_spatialEntries.Length < required)
            {
                var newCap = math.max(required, _spatialEntries.Length * 2);
                _spatialEntries.Dispose();
                _reordered.Dispose();
                _sortedToOriginal.Dispose();

                _spatialEntries = new NativeArray<SpatialEntry>(newCap, Allocator.Persistent);
                _reordered = new NativeArray<AvoidanceAgentState>(newCap, Allocator.Persistent);
                _sortedToOriginal = new NativeArray<int>(newCap, Allocator.Persistent);
            }

            if (_cellRanges.Capacity < requiredCellCapacity)
            {
                _cellRanges.Dispose();
                _cellRanges = new NativeParallelHashMap<ulong, int2>(requiredCellCapacity, Allocator.Persistent);
            }
        }
    }

    [UpdateInGroup(typeof(PathfindingMovementSystemGroup))]
    [UpdateAfter(typeof(PathLocalAvoidanceDotsSystem))]
    [BurstCompile]
    public partial struct ApplyAvoidanceToMotorInputSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var job = new WriteMotorInputJob();
            job.ScheduleParallel();
        }

        [BurstCompile]
        [WithAll(typeof(Simulate))]
        private partial struct WriteMotorInputJob : IJobEntity
        {
            public void Execute(
                in MotorConfig config,
                in PathFollowerAgent follower,
                in PathAvoidanceOutput output,
                ref MotorInput motorInput
            )
            {
                if (!follower.IsNavigating || !config.Settings.IsCreated)
                {
                    motorInput.DesiredDirection = float3.zero;
                    motorInput.UseRawWorld = true;
                    return;
                }

                var maxSpeed = math.max(0.01f, config.Settings.Value.Locomotion.MaxSpeed);
                var dir = output.SafeVelocity / maxSpeed;
                dir.y = 0f;
                var lenSq = math.lengthsq(dir);
                if (lenSq > 1f)
                {
                    dir *= math.rsqrt(lenSq);
                }

                motorInput.DesiredDirection = dir;
                motorInput.UseRawWorld = true;
            }
        }
    }
}
#endif
