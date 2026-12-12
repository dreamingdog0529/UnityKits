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

    public enum CrowdSurfaceTierSwitchReason : byte
    {
        None = 0,
        InitialOrca = 1,
        AgentCountThreshold = 2,
        CpuBudgetExceeded = 3,
        RecoveredToOrca = 4,
        CooldownBackoff = 5,
        WorldReset = 6,
    }

    public readonly struct CrowdAgentHandle : IEquatable<CrowdAgentHandle>
    {
        internal readonly int _worldId;
        internal readonly int _index;
        internal readonly uint _generation;

        public static CrowdAgentHandle Invalid => default;

        public bool IsValid => _worldId != 0 && _generation != 0u;

        internal CrowdAgentHandle(int worldId, int index, uint generation)
        {
            _worldId = worldId;
            _index = index;
            _generation = generation;
        }

        public bool Equals(CrowdAgentHandle other) =>
            _worldId == other._worldId && _index == other._index && _generation == other._generation;

        public override bool Equals(object? obj) => obj is CrowdAgentHandle other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_worldId, _index, _generation);

        public static bool operator ==(CrowdAgentHandle left, CrowdAgentHandle right) => left.Equals(right);

        public static bool operator !=(CrowdAgentHandle left, CrowdAgentHandle right) => !left.Equals(right);

        public override string ToString() =>
            IsValid ? $"CrowdAgent(w{_worldId}:{_index}:{_generation})" : "CrowdAgent(Invalid)";
    }

    public readonly struct CrowdGoalDescriptor : IEquatable<CrowdGoalDescriptor>
    {
        public const float DefaultRadius = 1.0f;
        public const float MinRadius = 0.05f;
        public const float MaxRadius = 64.0f;
        public const byte DefaultPriority = 100;

        private readonly byte _initialized;

        public int GoalId { get; }
        public NavVec3 Position { get; }
        public byte Priority { get; }
        public float Radius { get; }
        public bool IsDecoy { get; }

        internal bool IsInitialized => _initialized != 0;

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
                throw new ArgumentOutOfRangeException(nameof(goalId), goalId, "GoalId must be non-negative.");
            }

            if (!IsFinite(position))
            {
                throw new ArgumentException("Goal position must have finite coordinates.", nameof(position));
            }

            if (!float.IsFinite(radius) || radius < MinRadius || radius > MaxRadius)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(radius),
                    radius,
                    $"Goal radius must be finite and within [{MinRadius}, {MaxRadius}]."
                );
            }

            GoalId = goalId;
            Position = position;
            Priority = priority;
            Radius = radius;
            IsDecoy = isDecoy;
            _initialized = 1;
        }

        public static CrowdGoalDescriptor Create(int goalId, NavVec3 position) => new(goalId, position);

        public CrowdGoalDescriptor WithPriority(byte priority)
        {
            EnsureInitialized();
            return new(GoalId, Position, priority, Radius, IsDecoy);
        }

        public CrowdGoalDescriptor WithRadius(float radius)
        {
            EnsureInitialized();
            return new(GoalId, Position, Priority, radius, IsDecoy);
        }

        public CrowdGoalDescriptor WithDecoy(bool isDecoy)
        {
            EnsureInitialized();
            return new(GoalId, Position, Priority, Radius, isDecoy);
        }

        public bool Equals(CrowdGoalDescriptor other) =>
            _initialized == other._initialized
            && GoalId == other.GoalId
            && Position == other.Position
            && Priority == other.Priority
            && Radius.Equals(other.Radius)
            && IsDecoy == other.IsDecoy;

        public override bool Equals(object? obj) => obj is CrowdGoalDescriptor other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(_initialized, GoalId, Position, Priority, Radius, IsDecoy);

        public static bool operator ==(CrowdGoalDescriptor left, CrowdGoalDescriptor right) => left.Equals(right);

        public static bool operator !=(CrowdGoalDescriptor left, CrowdGoalDescriptor right) => !left.Equals(right);

        private void EnsureInitialized()
        {
            if (_initialized == 0)
            {
                throw new ArgumentException("CrowdGoalDescriptor must be constructed via a valid constructor.");
            }
        }

        private static bool IsFinite(NavVec3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    }

    public readonly struct CrowdAgentDescriptor
    {
        public const int SharedAllGoalsSlot = -1;
        public const float DefaultMaxSpeed = 5.0f;
        public const float MinMaxSpeed = 0.05f;
        public const float MaxAllowedSpeed = 100.0f;
        public const float MinAvoidanceRadius = 0.05f;
        public const float MaxAvoidanceRadius = 16.0f;
        public const float DefaultStoppingDistance = 1.0f;
        public const float MaxStoppingDistance = 64.0f;
        public const byte DefaultPriority = 128;

        private readonly byte _initialized;
        private readonly byte _hasExplicitAvoidanceRadius;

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

        internal bool IsInitialized => _initialized != 0;
        public bool HasExplicitAvoidanceRadius => _hasExplicitAvoidanceRadius != 0;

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
            float? avoidanceRadius = null
        )
        {
            if (!Enum.IsDefined(typeof(LocomotionMode), profile.Mode))
            {
                throw new ArgumentOutOfRangeException(nameof(profile), profile.Mode, "Invalid LocomotionMode.");
            }

            if (
                !float.IsFinite(profile.Radius)
                || profile.Radius < MinAvoidanceRadius
                || profile.Radius > MaxAvoidanceRadius
            )
            {
                throw new ArgumentOutOfRangeException(
                    nameof(profile),
                    profile.Radius,
                    $"Profile radius must be finite and within [{MinAvoidanceRadius}, {MaxAvoidanceRadius}]."
                );
            }

            if (!IsFinite(position))
            {
                throw new ArgumentException("Agent position must have finite coordinates.", nameof(position));
            }

            if (!IsFinite(surfaceNormal))
            {
                throw new ArgumentException("Surface normal must have finite coordinates.", nameof(surfaceNormal));
            }

            if (!float.IsFinite(maxSpeed) || maxSpeed < MinMaxSpeed || maxSpeed > MaxAllowedSpeed)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxSpeed),
                    maxSpeed,
                    $"MaxSpeed must be finite and within [{MinMaxSpeed}, {MaxAllowedSpeed}]."
                );
            }

            if (!float.IsFinite(stoppingDistance) || stoppingDistance < 0f || stoppingDistance > MaxStoppingDistance)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(stoppingDistance),
                    stoppingDistance,
                    $"StoppingDistance must be finite and within [0, {MaxStoppingDistance}]."
                );
            }

            if (goalId < SharedAllGoalsSlot)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(goalId),
                    goalId,
                    $"GoalId must be non-negative or SharedAllGoalsSlot ({SharedAllGoalsSlot})."
                );
            }

            float resolvedRadius;
            byte explicitRadiusFlag;
            if (avoidanceRadius.HasValue)
            {
                var explicitValue = avoidanceRadius.Value;
                if (
                    !float.IsFinite(explicitValue)
                    || explicitValue < MinAvoidanceRadius
                    || explicitValue > MaxAvoidanceRadius
                )
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(avoidanceRadius),
                        explicitValue,
                        $"AvoidanceRadius must be finite and within [{MinAvoidanceRadius}, {MaxAvoidanceRadius}]."
                    );
                }

                resolvedRadius = explicitValue;
                explicitRadiusFlag = 1;
            }
            else
            {
                resolvedRadius = profile.Radius;
                explicitRadiusFlag = 0;
            }

            Mode = profile.Mode;
            Profile = profile;
            Position = position;
            SurfaceNormal =
                surfaceNormal.LengthSquared > 1e-6f ? NavVec3.NormalizeSafe(surfaceNormal, NavVec3.Up) : NavVec3.Up;
            MaxSpeed = maxSpeed;
            Radius = resolvedRadius;
            StoppingDistance = stoppingDistance;
            GoalId = goalId;
            AvoidanceEnabled = avoidanceEnabled;
            LowAltitudeGroundAvoidance = lowAltitudeGroundAvoidance;
            Priority = priority;
            _hasExplicitAvoidanceRadius = explicitRadiusFlag;
            _initialized = 1;
        }

        public static CrowdAgentDescriptor Create(in AgentProfile profile, NavVec3 position) =>
            new(in profile, position);

        public CrowdAgentDescriptor WithSurfaceNormal(NavVec3 normal)
        {
            EnsureInitialized();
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
                _hasExplicitAvoidanceRadius != 0 ? Radius : null
            );
        }

        public CrowdAgentDescriptor WithMaxSpeed(float maxSpeed)
        {
            EnsureInitialized();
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
                _hasExplicitAvoidanceRadius != 0 ? Radius : null
            );
        }

        public CrowdAgentDescriptor WithAvoidanceRadius(float radius)
        {
            EnsureInitialized();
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
            EnsureInitialized();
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
                _hasExplicitAvoidanceRadius != 0 ? Radius : null
            );
        }

        public CrowdAgentDescriptor WithGoalId(int goalId)
        {
            EnsureInitialized();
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
                _hasExplicitAvoidanceRadius != 0 ? Radius : null
            );
        }

        public CrowdAgentDescriptor WithAvoidance(bool enabled, bool lowAltitudeGroundAvoidance = false)
        {
            EnsureInitialized();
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
                _hasExplicitAvoidanceRadius != 0 ? Radius : null
            );
        }

        public CrowdAgentDescriptor WithPriority(byte priority)
        {
            EnsureInitialized();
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
                _hasExplicitAvoidanceRadius != 0 ? Radius : null
            );
        }

        private void EnsureInitialized()
        {
            if (_initialized == 0)
            {
                throw new ArgumentException("CrowdAgentDescriptor must be constructed via a valid constructor.");
            }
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
        public long StepId { get; }
        public double TotalStepMs { get; }
        public double SharedPreprocessMs { get; }
        public double DestructionMs { get; }
        public double GroundMs { get; }
        public double SurfaceMs { get; }
        public double AirMs { get; }
        public double SyncMs { get; }
        public double SyncDispatchAndWaitMs { get; }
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
        public CrowdSurfaceAvoidanceTier ExecutedSurfaceAvoidanceTier { get; }
        public CrowdSurfaceAvoidanceTier NextSurfaceAvoidanceTier { get; }
        public CrowdSurfaceTierSwitchReason SurfaceTierSwitchReason { get; }
        public CrowdSurfaceAvoidanceTier SurfaceAvoidanceTier => ExecutedSurfaceAvoidanceTier;
        public int SurfaceTierSwitchCount { get; }

        public long SharedMemoryBytes { get; }
        public long GroundMemoryBytes { get; }
        public long SurfaceMemoryBytes { get; }
        public long AirMemoryBytes { get; }

        public long SharedPeakMemoryBytes { get; }
        public long GroundPeakMemoryBytes { get; }
        public long SurfacePeakMemoryBytes { get; }
        public long AirPeakMemoryBytes { get; }
        public long TotalPeakMemoryBytes { get; }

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
            CrowdSurfaceAvoidanceTier executedSurfaceAvoidanceTier,
            int surfaceTierSwitchCount,
            long sharedMemoryBytes,
            long groundMemoryBytes,
            long surfaceMemoryBytes,
            long airMemoryBytes,
            long stepId = 0,
            CrowdSurfaceAvoidanceTier? nextSurfaceAvoidanceTier = null,
            CrowdSurfaceTierSwitchReason surfaceTierSwitchReason = CrowdSurfaceTierSwitchReason.None,
            double syncDispatchAndWaitMs = 0.0,
            long sharedPeakMemoryBytes = -1,
            long groundPeakMemoryBytes = -1,
            long surfacePeakMemoryBytes = -1,
            long airPeakMemoryBytes = -1,
            long totalPeakMemoryBytes = -1
        )
        {
            StepId = stepId;
            TotalStepMs = totalStepMs;
            SharedPreprocessMs = sharedPreprocessMs;
            DestructionMs = destructionMs;
            GroundMs = groundMs;
            SurfaceMs = surfaceMs;
            AirMs = airMs;
            SyncMs = syncMs;
            SyncDispatchAndWaitMs = syncDispatchAndWaitMs;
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
            ExecutedSurfaceAvoidanceTier = executedSurfaceAvoidanceTier;
            NextSurfaceAvoidanceTier = nextSurfaceAvoidanceTier ?? executedSurfaceAvoidanceTier;
            SurfaceTierSwitchReason = surfaceTierSwitchReason;
            SurfaceTierSwitchCount = surfaceTierSwitchCount;
            SharedMemoryBytes = sharedMemoryBytes;
            GroundMemoryBytes = groundMemoryBytes;
            SurfaceMemoryBytes = surfaceMemoryBytes;
            AirMemoryBytes = airMemoryBytes;
            SharedPeakMemoryBytes = sharedPeakMemoryBytes >= 0 ? sharedPeakMemoryBytes : sharedMemoryBytes;
            GroundPeakMemoryBytes = groundPeakMemoryBytes >= 0 ? groundPeakMemoryBytes : groundMemoryBytes;
            SurfacePeakMemoryBytes = surfacePeakMemoryBytes >= 0 ? surfacePeakMemoryBytes : surfaceMemoryBytes;
            AirPeakMemoryBytes = airPeakMemoryBytes >= 0 ? airPeakMemoryBytes : airMemoryBytes;
            var currentTotal = sharedMemoryBytes + groundMemoryBytes + surfaceMemoryBytes + airMemoryBytes;
            TotalPeakMemoryBytes = totalPeakMemoryBytes >= 0 ? totalPeakMemoryBytes : currentTotal;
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
        public const int MinSurfaceSwitchAgentThreshold = 64;
        public const int MinSurfaceRecoveryAgentThreshold = 32;
        public const int DefaultSurfaceSwitchAgentThreshold = 750;
        public const int DefaultSurfaceRecoveryAgentThreshold = 600;
        public const float MinSurfaceSwitchCpuMs = 0.1f;
        public const float MaxSurfaceSwitchCpuMs = 16.0f;
        public const float DefaultSurfaceSwitchCpuMs = 0.95f;
        public const int MinSurfaceSwitchWindowFrames = 5;
        public const int MaxSurfaceSwitchWindowFrames = 300;
        public const int DefaultSurfaceSwitchWindowFrames = 30;
        public const int MinSurfaceSwitchCooldownFrames = 30;
        public const int MaxSurfaceSwitchCooldownFrames = 3600;
        public const int DefaultSurfaceSwitchCooldownFrames = 300;
        public const int MinDestructionChunksPerFrame = 1;
        public const int MaxDestructionChunksPerFrameLimit = 16;
        public const int DefaultMaxDestructionChunksPerFrame = 4;
        public const int MinGroundTileRebuildsPerFrame = 1;
        public const int MaxGroundTileRebuildsPerFrameLimit = 64;
        public const int DefaultMaxGroundTileRebuildsPerFrame = 4;
        public const int MinSurfaceChunkRebuildsPerFrame = 1;
        public const int MaxSurfaceChunkRebuildsPerFrameLimit = 64;
        public const int DefaultMaxSurfaceChunkRebuildsPerFrame = 4;
        public const int MinAirQueriesPerFrame = 1;
        public const int MaxAirQueriesPerFrameLimit = 64;
        public const int DefaultMaxAirQueriesPerFrame = 14;
        public const int MinAirMaxExpandedNodes = 128;
        public const int MaxAirMaxExpandedNodesLimit = 8192;
        public const int DefaultAirMaxExpandedNodes = 2048;
        public const float DefaultVelocitySmoothing = 0.25f;
        public const float MinAvoidanceCellSize = 0.5f;
        public const float MaxAvoidanceCellSize = 16.0f;
        public const float DefaultAvoidanceCellSize = 2.0f;
        public const float DefaultOpenSpacePersonalSpaceScale = 1.0f;
        public const float MaxOpenSpacePersonalSpaceScale = 2.5f;
        public const float MaxStepDeltaTimeSeconds = 0.1f;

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
            set
            {
                if (!Enum.IsDefined(typeof(CrowdMemoryTier), value))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Invalid CrowdMemoryTier.");
                }

                _memoryTier = value;
            }
        }

        public int InitialAgentCapacity
        {
            get => _initialAgentCapacity;
            set =>
                _initialAgentCapacity = ValidateIntRange(
                    value,
                    MinInitialCapacity,
                    MaxInitialCapacity,
                    nameof(InitialAgentCapacity)
                );
        }

        public int MaxGoals
        {
            get => _maxGoals;
            set => _maxGoals = ValidateIntRange(value, 1, DefaultMaxGoals, nameof(MaxGoals));
        }

        public bool EnableLowAltitudeGroundSurfaceAvoidance
        {
            get => _enableLowAltitudeGroundSurfaceAvoidance;
            set => _enableLowAltitudeGroundSurfaceAvoidance = value;
        }

        public int SurfaceAutoSwitchAgentThreshold
        {
            get => _surfaceAutoSwitchAgentThreshold;
            set =>
                _surfaceAutoSwitchAgentThreshold = ValidateIntRange(
                    value,
                    MinSurfaceSwitchAgentThreshold,
                    MaxInitialCapacity,
                    nameof(SurfaceAutoSwitchAgentThreshold)
                );
        }

        public int SurfaceAutoSwitchRecoveryAgentThreshold
        {
            get => _surfaceAutoSwitchRecoveryAgentThreshold;
            set =>
                _surfaceAutoSwitchRecoveryAgentThreshold = ValidateIntRange(
                    value,
                    MinSurfaceRecoveryAgentThreshold,
                    MaxInitialCapacity - 1,
                    nameof(SurfaceAutoSwitchRecoveryAgentThreshold)
                );
        }

        public float SurfaceAutoSwitchCpuThresholdMs
        {
            get => _surfaceAutoSwitchCpuThresholdMs;
            set =>
                _surfaceAutoSwitchCpuThresholdMs = ValidateFloatRange(
                    value,
                    MinSurfaceSwitchCpuMs,
                    MaxSurfaceSwitchCpuMs,
                    nameof(SurfaceAutoSwitchCpuThresholdMs)
                );
        }

        public int SurfaceAutoSwitchWindowFrames
        {
            get => _surfaceAutoSwitchWindowFrames;
            set =>
                _surfaceAutoSwitchWindowFrames = ValidateIntRange(
                    value,
                    MinSurfaceSwitchWindowFrames,
                    MaxSurfaceSwitchWindowFrames,
                    nameof(SurfaceAutoSwitchWindowFrames)
                );
        }

        public int SurfaceAutoSwitchCooldownFrames
        {
            get => _surfaceAutoSwitchCooldownFrames;
            set =>
                _surfaceAutoSwitchCooldownFrames = ValidateIntRange(
                    value,
                    MinSurfaceSwitchCooldownFrames,
                    MaxSurfaceSwitchCooldownFrames,
                    nameof(SurfaceAutoSwitchCooldownFrames)
                );
        }

        public int MaxDestructionChunksPerFrame
        {
            get => _maxDestructionChunksPerFrame;
            set =>
                _maxDestructionChunksPerFrame = ValidateIntRange(
                    value,
                    MinDestructionChunksPerFrame,
                    MaxDestructionChunksPerFrameLimit,
                    nameof(MaxDestructionChunksPerFrame)
                );
        }

        public int MaxGroundTileRebuildsPerFrame
        {
            get => _maxGroundTileRebuildsPerFrame;
            set =>
                _maxGroundTileRebuildsPerFrame = ValidateIntRange(
                    value,
                    MinGroundTileRebuildsPerFrame,
                    MaxGroundTileRebuildsPerFrameLimit,
                    nameof(MaxGroundTileRebuildsPerFrame)
                );
        }

        public int MaxSurfaceChunkRebuildsPerFrame
        {
            get => _maxSurfaceChunkRebuildsPerFrame;
            set =>
                _maxSurfaceChunkRebuildsPerFrame = ValidateIntRange(
                    value,
                    MinSurfaceChunkRebuildsPerFrame,
                    MaxSurfaceChunkRebuildsPerFrameLimit,
                    nameof(MaxSurfaceChunkRebuildsPerFrame)
                );
        }

        public int MaxAirQueriesPerFrame
        {
            get => _maxAirQueriesPerFrame;
            set =>
                _maxAirQueriesPerFrame = ValidateIntRange(
                    value,
                    MinAirQueriesPerFrame,
                    MaxAirQueriesPerFrameLimit,
                    nameof(MaxAirQueriesPerFrame)
                );
        }

        public int AirMaxExpandedNodes
        {
            get => _airMaxExpandedNodes;
            set =>
                _airMaxExpandedNodes = ValidateIntRange(
                    value,
                    MinAirMaxExpandedNodes,
                    MaxAirMaxExpandedNodesLimit,
                    nameof(AirMaxExpandedNodes)
                );
        }

        public float VelocitySmoothing
        {
            get => _velocitySmoothing;
            set => _velocitySmoothing = ValidateFloatRange(value, 0f, 1f, nameof(VelocitySmoothing));
        }

        public float AvoidanceCellSize
        {
            get => _avoidanceCellSize;
            set =>
                _avoidanceCellSize = ValidateFloatRange(
                    value,
                    MinAvoidanceCellSize,
                    MaxAvoidanceCellSize,
                    nameof(AvoidanceCellSize)
                );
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

        public float OpenSpacePersonalSpaceScale
        {
            get => _openSpacePersonalSpaceScale;
            set =>
                _openSpacePersonalSpaceScale = ValidateFloatRange(
                    value,
                    DefaultOpenSpacePersonalSpaceScale,
                    MaxOpenSpacePersonalSpaceScale,
                    nameof(OpenSpacePersonalSpaceScale)
                );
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
            MemoryTier = _memoryTier;
            InitialAgentCapacity = _initialAgentCapacity;
            MaxGoals = _maxGoals;
            SurfaceAutoSwitchAgentThreshold = _surfaceAutoSwitchAgentThreshold;
            SurfaceAutoSwitchRecoveryAgentThreshold = _surfaceAutoSwitchRecoveryAgentThreshold;
            if (_surfaceAutoSwitchRecoveryAgentThreshold >= _surfaceAutoSwitchAgentThreshold)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(SurfaceAutoSwitchRecoveryAgentThreshold),
                    _surfaceAutoSwitchRecoveryAgentThreshold,
                    $"Recovery threshold must be strictly less than switch threshold ({_surfaceAutoSwitchAgentThreshold})."
                );
            }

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

        private static int ValidateIntRange(int value, int min, int max, string paramName)
        {
            if (value < min || value > max)
            {
                throw new ArgumentOutOfRangeException(paramName, value, $"{paramName} must be within [{min}, {max}].");
            }

            return value;
        }

        private static float ValidateFloatRange(float value, float min, float max, string paramName)
        {
            if (!float.IsFinite(value) || value < min || value > max)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    value,
                    $"{paramName} must be finite and within [{min}, {max}]."
                );
            }

            return value;
        }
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
        void CompletePendingPhysicsQueries();
        void Step(float deltaTime);
    }
}
