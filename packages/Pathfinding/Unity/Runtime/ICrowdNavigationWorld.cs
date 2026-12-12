using System;

namespace UnityKits.Pathfinding
{
    public enum CrowdAgentStatus : byte
    {
        Moving = 0,
        Arrived = 1,
        WaitingForPath = 2,
        Falling = 3,
        EscapingConfinement = 4,
        Unreachable = 5,
        Removed = 6,
    }

    public enum CrowdMemoryTier : byte
    {
        Tier1Budget64MiB = 0,
        Tier2Budget128MiB = 1,
        Tier3BandABudget128MiB = 2,
        Tier3BandBBudget128MiB = 3,
    }

    public enum CrowdSurfaceAvoidanceTier : byte
    {
        Orca = 0,
        SoftRepulsion = 1,
    }

    public readonly struct CrowdAgentHandle : IEquatable<CrowdAgentHandle>
    {
        internal readonly int _index;
        internal readonly uint _generation;

        public static CrowdAgentHandle Invalid => default;

        public bool IsValid => _generation != 0u;

        internal CrowdAgentHandle(int index, uint generation)
        {
            _index = index;
            _generation = generation;
        }

        public bool Equals(CrowdAgentHandle other) => _index == other._index && _generation == other._generation;

        public override bool Equals(object? obj) => obj is CrowdAgentHandle other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_index, _generation);

        public static bool operator ==(CrowdAgentHandle left, CrowdAgentHandle right) => left.Equals(right);

        public static bool operator !=(CrowdAgentHandle left, CrowdAgentHandle right) => !left.Equals(right);

        public override string ToString() => IsValid ? $"CrowdAgent({_index}:{_generation})" : "CrowdAgent(Invalid)";
    }

    public readonly struct CrowdGoalDescriptor : IEquatable<CrowdGoalDescriptor>
    {
        public const float DefaultRadius = 1.0f;
        public const float MinRadius = 0.05f;
        public const float MaxRadius = 64.0f;
        public const byte DefaultPriority = 100;

        public int GoalId { get; }
        public NavVec3 Position { get; }
        public byte Priority { get; }
        public float Radius { get; }
        public bool IsDecoy { get; }

        public CrowdGoalDescriptor(
            int goalId,
            NavVec3 position,
            byte priority = DefaultPriority,
            float radius = DefaultRadius,
            bool isDecoy = false
        )
        {
            if (goalId < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(goalId), "GoalId must be non-negative.");
            }

            if (!IsFinite(position))
            {
                throw new ArgumentException("Goal position must have finite coordinates.", nameof(position));
            }

            GoalId = goalId;
            Position = position;
            Priority = priority;
            Radius = float.IsFinite(radius) ? Math.Clamp(radius, MinRadius, MaxRadius) : DefaultRadius;
            IsDecoy = isDecoy;
        }

        public static CrowdGoalDescriptor Create(int goalId, NavVec3 position) => new(goalId, position);

        public CrowdGoalDescriptor WithPriority(byte priority) => new(GoalId, Position, priority, Radius, IsDecoy);

        public CrowdGoalDescriptor WithRadius(float radius) => new(GoalId, Position, Priority, radius, IsDecoy);

        public CrowdGoalDescriptor WithDecoy(bool isDecoy) => new(GoalId, Position, Priority, Radius, isDecoy);

        public bool Equals(CrowdGoalDescriptor other) =>
            GoalId == other.GoalId
            && Position == other.Position
            && Priority == other.Priority
            && Radius.Equals(other.Radius)
            && IsDecoy == other.IsDecoy;

        public override bool Equals(object? obj) => obj is CrowdGoalDescriptor other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(GoalId, Position, Priority, Radius, IsDecoy);

        public static bool operator ==(CrowdGoalDescriptor left, CrowdGoalDescriptor right) => left.Equals(right);

        public static bool operator !=(CrowdGoalDescriptor left, CrowdGoalDescriptor right) => !left.Equals(right);

        private static bool IsFinite(NavVec3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    }

    public readonly struct CrowdAgentDescriptor
    {
        public const int SharedAllGoalsSlot = -1;
        public const float DefaultMaxSpeed = 5.0f;
        public const float MinMaxSpeed = 0.05f;
        public const float MaxAllowedSpeed = 100.0f;
        public const float DefaultStoppingDistance = 1.0f;
        public const float MaxStoppingDistance = 64.0f;
        public const byte DefaultPriority = 128;

        public LocomotionMode Mode { get; }
        public AgentProfile Profile { get; }
        public NavVec3 Position { get; }
        public NavVec3 SurfaceNormal { get; }
        public float MaxSpeed { get; }
        public float Radius { get; }
        public float StoppingDistance { get; }
        public int GoalId { get; }
        public bool AvoidanceEnabled { get; }
        public bool LowAltitudeGroundAvoidance { get; }
        public byte Priority { get; }

        public CrowdAgentDescriptor(
            in AgentProfile profile,
            NavVec3 position,
            NavVec3 surfaceNormal = default,
            float maxSpeed = DefaultMaxSpeed,
            float stoppingDistance = DefaultStoppingDistance,
            int goalId = SharedAllGoalsSlot,
            bool avoidanceEnabled = true,
            bool lowAltitudeGroundAvoidance = false,
            byte priority = DefaultPriority,
            float avoidanceRadius = 0f
        )
        {
            if (!IsFinite(position))
            {
                throw new ArgumentException("Agent position must have finite coordinates.", nameof(position));
            }

            if (!IsFinite(surfaceNormal))
            {
                throw new ArgumentException("Surface normal must have finite coordinates.", nameof(surfaceNormal));
            }

            Mode = profile.Mode;
            Profile = profile;
            Position = position;
            SurfaceNormal =
                surfaceNormal.LengthSquared > 1e-6f ? NavVec3.NormalizeSafe(surfaceNormal, NavVec3.Up) : NavVec3.Up;
            MaxSpeed = float.IsFinite(maxSpeed) ? Math.Clamp(maxSpeed, MinMaxSpeed, MaxAllowedSpeed) : DefaultMaxSpeed;
            Radius =
                float.IsFinite(avoidanceRadius) && avoidanceRadius > 0.01f
                    ? Math.Clamp(avoidanceRadius, 0.05f, 16.0f)
                    : profile.Radius;
            StoppingDistance = float.IsFinite(stoppingDistance)
                ? Math.Clamp(stoppingDistance, 0f, MaxStoppingDistance)
                : DefaultStoppingDistance;
            GoalId = goalId < 0 ? SharedAllGoalsSlot : goalId;
            AvoidanceEnabled = avoidanceEnabled;
            LowAltitudeGroundAvoidance = lowAltitudeGroundAvoidance;
            Priority = priority;
        }

        public static CrowdAgentDescriptor Create(in AgentProfile profile, NavVec3 position) =>
            new(in profile, position);

        public CrowdAgentDescriptor WithSurfaceNormal(NavVec3 normal)
        {
            var profile = Profile;
            return new(
                in profile,
                Position,
                normal,
                MaxSpeed,
                StoppingDistance,
                GoalId,
                AvoidanceEnabled,
                LowAltitudeGroundAvoidance,
                Priority,
                Radius
            );
        }

        public CrowdAgentDescriptor WithMaxSpeed(float maxSpeed)
        {
            var profile = Profile;
            return new(
                in profile,
                Position,
                SurfaceNormal,
                maxSpeed,
                StoppingDistance,
                GoalId,
                AvoidanceEnabled,
                LowAltitudeGroundAvoidance,
                Priority,
                Radius
            );
        }

        public CrowdAgentDescriptor WithAvoidanceRadius(float radius)
        {
            var profile = Profile;
            return new(
                in profile,
                Position,
                SurfaceNormal,
                MaxSpeed,
                StoppingDistance,
                GoalId,
                AvoidanceEnabled,
                LowAltitudeGroundAvoidance,
                Priority,
                radius
            );
        }

        public CrowdAgentDescriptor WithStoppingDistance(float stoppingDistance)
        {
            var profile = Profile;
            return new(
                in profile,
                Position,
                SurfaceNormal,
                MaxSpeed,
                stoppingDistance,
                GoalId,
                AvoidanceEnabled,
                LowAltitudeGroundAvoidance,
                Priority,
                Radius
            );
        }

        public CrowdAgentDescriptor WithGoalId(int goalId)
        {
            var profile = Profile;
            return new(
                in profile,
                Position,
                SurfaceNormal,
                MaxSpeed,
                StoppingDistance,
                goalId,
                AvoidanceEnabled,
                LowAltitudeGroundAvoidance,
                Priority,
                Radius
            );
        }

        public CrowdAgentDescriptor WithAvoidance(bool enabled, bool lowAltitudeGroundAvoidance = false)
        {
            var profile = Profile;
            return new(
                in profile,
                Position,
                SurfaceNormal,
                MaxSpeed,
                StoppingDistance,
                GoalId,
                enabled,
                lowAltitudeGroundAvoidance,
                Priority,
                Radius
            );
        }

        public CrowdAgentDescriptor WithPriority(byte priority)
        {
            var profile = Profile;
            return new(
                in profile,
                Position,
                SurfaceNormal,
                MaxSpeed,
                StoppingDistance,
                GoalId,
                AvoidanceEnabled,
                LowAltitudeGroundAvoidance,
                priority,
                Radius
            );
        }

        private static bool IsFinite(NavVec3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    }

    public readonly struct CrowdAgentStateSnapshot
    {
        public CrowdAgentHandle Handle { get; }
        public LocomotionMode Mode { get; }
        public CrowdAgentStatus Status { get; }
        public NavVec3 Position { get; }
        public NavVec3 Velocity { get; }
        public NavVec3 SurfaceNormal { get; }
        public float DistanceToGoal { get; }
        public int AssignedGoalSlot { get; }
        public CrowdSurfaceAvoidanceTier ActiveAvoidanceTier { get; }

        public CrowdAgentStateSnapshot(
            CrowdAgentHandle handle,
            LocomotionMode mode,
            CrowdAgentStatus status,
            NavVec3 position,
            NavVec3 velocity,
            NavVec3 surfaceNormal,
            float distanceToGoal,
            int assignedGoalSlot,
            CrowdSurfaceAvoidanceTier activeAvoidanceTier
        )
        {
            Handle = handle;
            Mode = mode;
            Status = status;
            Position = position;
            Velocity = velocity;
            SurfaceNormal = surfaceNormal;
            DistanceToGoal = distanceToGoal;
            AssignedGoalSlot = assignedGoalSlot;
            ActiveAvoidanceTier = activeAvoidanceTier;
        }
    }

    public readonly struct CrowdStepMetrics
    {
        public double TotalStepMs { get; }
        public double SharedPreprocessMs { get; }
        public double DestructionMs { get; }
        public double GroundMs { get; }
        public double SurfaceMs { get; }
        public double AirMs { get; }
        public double SyncMs { get; }
        public double TransformSyncMs { get; }

        public int GroundAgentCount { get; }
        public int SurfaceAgentCount { get; }
        public int AirAgentCount { get; }
        public int GroundActiveTileCount { get; }
        public int SurfaceActiveChunkCount { get; }
        public int AirQueriesExecuted { get; }
        public int AirConfinementEscapes { get; }
        public int GroundLruEvictions { get; }
        public int SurfaceLruEvictions { get; }
        public int PendingDestructionChunks { get; }
        public CrowdSurfaceAvoidanceTier SurfaceAvoidanceTier { get; }
        public int SurfaceTierSwitchCount { get; }

        public long SharedMemoryBytes { get; }
        public long GroundMemoryBytes { get; }
        public long SurfaceMemoryBytes { get; }
        public long AirMemoryBytes { get; }

        public int TotalAgentCount => GroundAgentCount + SurfaceAgentCount + AirAgentCount;
        public long TotalMemoryBytes => SharedMemoryBytes + GroundMemoryBytes + SurfaceMemoryBytes + AirMemoryBytes;

        public CrowdStepMetrics(
            double totalStepMs,
            double sharedPreprocessMs,
            double destructionMs,
            double groundMs,
            double surfaceMs,
            double airMs,
            double syncMs,
            double transformSyncMs,
            int groundAgentCount,
            int surfaceAgentCount,
            int airAgentCount,
            int groundActiveTileCount,
            int surfaceActiveChunkCount,
            int airQueriesExecuted,
            int airConfinementEscapes,
            int groundLruEvictions,
            int surfaceLruEvictions,
            int pendingDestructionChunks,
            CrowdSurfaceAvoidanceTier surfaceAvoidanceTier,
            int surfaceTierSwitchCount,
            long sharedMemoryBytes,
            long groundMemoryBytes,
            long surfaceMemoryBytes,
            long airMemoryBytes
        )
        {
            TotalStepMs = totalStepMs;
            SharedPreprocessMs = sharedPreprocessMs;
            DestructionMs = destructionMs;
            GroundMs = groundMs;
            SurfaceMs = surfaceMs;
            AirMs = airMs;
            SyncMs = syncMs;
            TransformSyncMs = transformSyncMs;
            GroundAgentCount = groundAgentCount;
            SurfaceAgentCount = surfaceAgentCount;
            AirAgentCount = airAgentCount;
            GroundActiveTileCount = groundActiveTileCount;
            SurfaceActiveChunkCount = surfaceActiveChunkCount;
            AirQueriesExecuted = airQueriesExecuted;
            AirConfinementEscapes = airConfinementEscapes;
            GroundLruEvictions = groundLruEvictions;
            SurfaceLruEvictions = surfaceLruEvictions;
            PendingDestructionChunks = pendingDestructionChunks;
            SurfaceAvoidanceTier = surfaceAvoidanceTier;
            SurfaceTierSwitchCount = surfaceTierSwitchCount;
            SharedMemoryBytes = sharedMemoryBytes;
            GroundMemoryBytes = groundMemoryBytes;
            SurfaceMemoryBytes = surfaceMemoryBytes;
            AirMemoryBytes = airMemoryBytes;
        }
    }

    [Serializable]
    public sealed class CrowdWorldSettings
    {
        public const int LogicalGoalSlotCount = 5;
        public const int DefaultMaxGoals = 16;
        public const int MinInitialCapacity = 16;
        public const int MaxInitialCapacity = 16384;
        public const int DefaultInitialCapacity = 1024;
        public const int DefaultSurfaceSwitchAgentThreshold = 750;
        public const int DefaultSurfaceRecoveryAgentThreshold = 600;
        public const float DefaultSurfaceSwitchCpuMs = 0.95f;
        public const int DefaultSurfaceSwitchWindowFrames = 30;
        public const int DefaultSurfaceSwitchCooldownFrames = 300;
        public const int DefaultMaxDestructionChunksPerFrame = 2;
        public const int DefaultMaxGroundTileRebuildsPerFrame = 4;
        public const int DefaultMaxSurfaceChunkRebuildsPerFrame = 4;
        public const int DefaultMaxAirQueriesPerFrame = 6;
        public const int DefaultAirMaxExpandedNodes = 384;
        public const float DefaultVelocitySmoothing = 0.25f;
        public const float DefaultAvoidanceCellSize = 2.0f;
        public const float DefaultOpenSpacePersonalSpaceScale = 1.0f;
        public const float MaxOpenSpacePersonalSpaceScale = 2.5f;

        private CrowdMemoryTier _memoryTier = CrowdMemoryTier.Tier1Budget64MiB;
        private int _initialAgentCapacity = DefaultInitialCapacity;
        private int _maxGoals = DefaultMaxGoals;
        private bool _enableLowAltitudeGroundSurfaceAvoidance;
        private int _surfaceAutoSwitchAgentThreshold = DefaultSurfaceSwitchAgentThreshold;
        private int _surfaceAutoSwitchRecoveryAgentThreshold = DefaultSurfaceRecoveryAgentThreshold;
        private float _surfaceAutoSwitchCpuThresholdMs = DefaultSurfaceSwitchCpuMs;
        private int _surfaceAutoSwitchWindowFrames = DefaultSurfaceSwitchWindowFrames;
        private int _surfaceAutoSwitchCooldownFrames = DefaultSurfaceSwitchCooldownFrames;
        private int _maxDestructionChunksPerFrame = DefaultMaxDestructionChunksPerFrame;
        private int _maxGroundTileRebuildsPerFrame = DefaultMaxGroundTileRebuildsPerFrame;
        private int _maxSurfaceChunkRebuildsPerFrame = DefaultMaxSurfaceChunkRebuildsPerFrame;
        private int _maxAirQueriesPerFrame = DefaultMaxAirQueriesPerFrame;
        private int _airMaxExpandedNodes = DefaultAirMaxExpandedNodes;
        private float _velocitySmoothing = DefaultVelocitySmoothing;
        private float _avoidanceCellSize = DefaultAvoidanceCellSize;
        private bool _enableStaticBoundaryConstraints = true;
        private bool _enablePhysicsFootholdRaycast = true;
        private int _surfacePhysicsLayerMask = ~0;
        private bool _enableGround32x32TileFallback;
        private float _openSpacePersonalSpaceScale = DefaultOpenSpacePersonalSpaceScale;

        public CrowdMemoryTier MemoryTier
        {
            get => _memoryTier;
            set => _memoryTier = value;
        }

        public int InitialAgentCapacity
        {
            get => _initialAgentCapacity;
            set => _initialAgentCapacity = Math.Clamp(value, MinInitialCapacity, MaxInitialCapacity);
        }

        public int MaxGoals
        {
            get => _maxGoals;
            set => _maxGoals = Math.Clamp(value, 1, DefaultMaxGoals);
        }

        public bool EnableLowAltitudeGroundSurfaceAvoidance
        {
            get => _enableLowAltitudeGroundSurfaceAvoidance;
            set => _enableLowAltitudeGroundSurfaceAvoidance = value;
        }

        public int SurfaceAutoSwitchAgentThreshold
        {
            get => _surfaceAutoSwitchAgentThreshold;
            set => _surfaceAutoSwitchAgentThreshold = Math.Clamp(value, 64, MaxInitialCapacity);
        }

        public int SurfaceAutoSwitchRecoveryAgentThreshold
        {
            get => _surfaceAutoSwitchRecoveryAgentThreshold;
            set =>
                _surfaceAutoSwitchRecoveryAgentThreshold = Math.Clamp(
                    value,
                    32,
                    Math.Max(32, _surfaceAutoSwitchAgentThreshold - 1)
                );
        }

        public float SurfaceAutoSwitchCpuThresholdMs
        {
            get => _surfaceAutoSwitchCpuThresholdMs;
            set => _surfaceAutoSwitchCpuThresholdMs = SanitizeRange(value, 0.1f, 16.0f, DefaultSurfaceSwitchCpuMs);
        }

        public int SurfaceAutoSwitchWindowFrames
        {
            get => _surfaceAutoSwitchWindowFrames;
            set => _surfaceAutoSwitchWindowFrames = Math.Clamp(value, 5, 300);
        }

        public int SurfaceAutoSwitchCooldownFrames
        {
            get => _surfaceAutoSwitchCooldownFrames;
            set => _surfaceAutoSwitchCooldownFrames = Math.Clamp(value, 30, 3600);
        }

        public int MaxDestructionChunksPerFrame
        {
            get => _maxDestructionChunksPerFrame;
            set => _maxDestructionChunksPerFrame = Math.Clamp(value, 1, 16);
        }

        public int MaxGroundTileRebuildsPerFrame
        {
            get => _maxGroundTileRebuildsPerFrame;
            set => _maxGroundTileRebuildsPerFrame = Math.Clamp(value, 1, 64);
        }

        public int MaxSurfaceChunkRebuildsPerFrame
        {
            get => _maxSurfaceChunkRebuildsPerFrame;
            set => _maxSurfaceChunkRebuildsPerFrame = Math.Clamp(value, 1, 64);
        }

        public int MaxAirQueriesPerFrame
        {
            get => _maxAirQueriesPerFrame;
            set => _maxAirQueriesPerFrame = Math.Clamp(value, 1, 64);
        }

        public int AirMaxExpandedNodes
        {
            get => _airMaxExpandedNodes;
            set => _airMaxExpandedNodes = Math.Clamp(value, 128, 8192);
        }

        public float VelocitySmoothing
        {
            get => _velocitySmoothing;
            set => _velocitySmoothing = SanitizeRange(value, 0f, 1f, DefaultVelocitySmoothing);
        }

        public float AvoidanceCellSize
        {
            get => _avoidanceCellSize;
            set => _avoidanceCellSize = SanitizeRange(value, 0.5f, 16f, DefaultAvoidanceCellSize);
        }

        public bool EnableStaticBoundaryConstraints
        {
            get => _enableStaticBoundaryConstraints;
            set => _enableStaticBoundaryConstraints = value;
        }

        public bool EnablePhysicsFootholdRaycast
        {
            get => _enablePhysicsFootholdRaycast;
            set => _enablePhysicsFootholdRaycast = value;
        }

        public int SurfacePhysicsLayerMask
        {
            get => _surfacePhysicsLayerMask;
            set => _surfacePhysicsLayerMask = value;
        }

        public bool EnableGround32x32TileFallback
        {
            get => _enableGround32x32TileFallback;
            set => _enableGround32x32TileFallback = value;
        }

        public CrowdWorldSettings WithMemoryTier(CrowdMemoryTier tier)
        {
            MemoryTier = tier;
            return this;
        }

        public CrowdWorldSettings WithInitialAgentCapacity(int capacity)
        {
            InitialAgentCapacity = capacity;
            return this;
        }

        public CrowdWorldSettings WithLowAltitudeGroundSurfaceAvoidance(bool enabled)
        {
            EnableLowAltitudeGroundSurfaceAvoidance = enabled;
            return this;
        }

        public CrowdWorldSettings WithVelocitySmoothing(float smoothing)
        {
            VelocitySmoothing = smoothing;
            return this;
        }

        public CrowdWorldSettings WithStaticBoundaryConstraints(bool enabled)
        {
            EnableStaticBoundaryConstraints = enabled;
            return this;
        }

        public CrowdWorldSettings WithPhysicsFootholdRaycast(bool enabled, int layerMask = ~0)
        {
            EnablePhysicsFootholdRaycast = enabled;
            SurfacePhysicsLayerMask = layerMask;
            return this;
        }

        public float OpenSpacePersonalSpaceScale
        {
            get => _openSpacePersonalSpaceScale;
            set =>
                _openSpacePersonalSpaceScale = SanitizeRange(
                    value,
                    DefaultOpenSpacePersonalSpaceScale,
                    MaxOpenSpacePersonalSpaceScale,
                    DefaultOpenSpacePersonalSpaceScale
                );
        }

        public CrowdWorldSettings WithOpenSpacePersonalSpaceScale(float scale)
        {
            OpenSpacePersonalSpaceScale = scale;
            return this;
        }

        public CrowdWorldSettings WithGround32x32TileFallback(bool enabled)
        {
            EnableGround32x32TileFallback = enabled;
            return this;
        }

        public CrowdWorldSettings Validate()
        {
            InitialAgentCapacity = _initialAgentCapacity;
            MaxGoals = _maxGoals;
            SurfaceAutoSwitchAgentThreshold = _surfaceAutoSwitchAgentThreshold;
            SurfaceAutoSwitchRecoveryAgentThreshold = _surfaceAutoSwitchRecoveryAgentThreshold;
            SurfaceAutoSwitchCpuThresholdMs = _surfaceAutoSwitchCpuThresholdMs;
            SurfaceAutoSwitchWindowFrames = _surfaceAutoSwitchWindowFrames;
            SurfaceAutoSwitchCooldownFrames = _surfaceAutoSwitchCooldownFrames;
            MaxDestructionChunksPerFrame = _maxDestructionChunksPerFrame;
            MaxGroundTileRebuildsPerFrame = _maxGroundTileRebuildsPerFrame;
            MaxSurfaceChunkRebuildsPerFrame = _maxSurfaceChunkRebuildsPerFrame;
            MaxAirQueriesPerFrame = _maxAirQueriesPerFrame;
            AirMaxExpandedNodes = _airMaxExpandedNodes;
            VelocitySmoothing = _velocitySmoothing;
            AvoidanceCellSize = _avoidanceCellSize;
            OpenSpacePersonalSpaceScale = _openSpacePersonalSpaceScale;
            return this;
        }

        public CrowdWorldSettings Clone() =>
            new()
            {
                MemoryTier = MemoryTier,
                InitialAgentCapacity = InitialAgentCapacity,
                MaxGoals = MaxGoals,
                EnableLowAltitudeGroundSurfaceAvoidance = EnableLowAltitudeGroundSurfaceAvoidance,
                SurfaceAutoSwitchAgentThreshold = SurfaceAutoSwitchAgentThreshold,
                SurfaceAutoSwitchRecoveryAgentThreshold = SurfaceAutoSwitchRecoveryAgentThreshold,
                SurfaceAutoSwitchCpuThresholdMs = SurfaceAutoSwitchCpuThresholdMs,
                SurfaceAutoSwitchWindowFrames = SurfaceAutoSwitchWindowFrames,
                SurfaceAutoSwitchCooldownFrames = SurfaceAutoSwitchCooldownFrames,
                MaxDestructionChunksPerFrame = MaxDestructionChunksPerFrame,
                MaxGroundTileRebuildsPerFrame = MaxGroundTileRebuildsPerFrame,
                MaxSurfaceChunkRebuildsPerFrame = MaxSurfaceChunkRebuildsPerFrame,
                MaxAirQueriesPerFrame = MaxAirQueriesPerFrame,
                AirMaxExpandedNodes = AirMaxExpandedNodes,
                VelocitySmoothing = VelocitySmoothing,
                AvoidanceCellSize = AvoidanceCellSize,
                EnableStaticBoundaryConstraints = EnableStaticBoundaryConstraints,
                EnablePhysicsFootholdRaycast = EnablePhysicsFootholdRaycast,
                SurfacePhysicsLayerMask = SurfacePhysicsLayerMask,
                EnableGround32x32TileFallback = EnableGround32x32TileFallback,
                OpenSpacePersonalSpaceScale = OpenSpacePersonalSpaceScale,
            };

        private static float SanitizeRange(float value, float min, float max, float fallback) =>
            float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
    }

    public interface ICrowdNavigationWorld : IDisposable
    {
        CrowdWorldSettings Settings { get; }
        uint WorldVersion { get; }
        int ActiveAgentCount { get; }
        int ActiveGoalCount { get; }
        CrowdStepMetrics LastMetrics { get; }

        CrowdAgentHandle AddAgent(in CrowdAgentDescriptor descriptor);
        bool RemoveAgent(CrowdAgentHandle handle);
        bool TryGetAgentState(CrowdAgentHandle handle, out CrowdAgentStateSnapshot state);
        bool SetAgentPosition(CrowdAgentHandle handle, NavVec3 position, NavVec3 surfaceNormal = default);
        bool SetAgentGoal(CrowdAgentHandle handle, int goalId);

        void SetGoals(ReadOnlySpan<CrowdGoalDescriptor> goals);
        void ClearGoals();
        void SetFocusPosition(NavVec3 worldPosition);
        void ClearFocusPosition();
        void NotifyTerrainChanged(NavBounds worldBounds);
        void Step(float deltaTime);
    }
}
