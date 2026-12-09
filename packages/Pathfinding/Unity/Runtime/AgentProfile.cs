using System;

namespace UnityKits.Pathfinding
{
    public readonly struct AgentProfile : IEquatable<AgentProfile>
    {
        public const uint AllAreasMask = uint.MaxValue;

        public LocomotionMode Mode { get; }
        public PathSmoothingMode Smoothing { get; }
        public float Radius { get; }
        public float Height { get; }
        public uint AreaMask { get; }
        public AreaCostTable AreaCosts { get; }
        public float MinAreaCostMultiplier { get; }
        public float MaxSlopeAngleDegrees { get; }
        public float MaxStepHeight { get; }
        public float MaxDropHeight { get; }
        public float MaxSurfaceAngleDeltaDegrees { get; }
        public float WallCostMultiplier { get; }
        public float PreferredWallClearance { get; }
        public float VerticalCostMultiplier { get; }
        public float TurnRadius { get; }

        public AgentProfile(
            LocomotionMode mode,
            PathSmoothingMode smoothing,
            float radius,
            float height,
            uint areaMask,
            AreaCostTable areaCosts,
            float maxSlopeAngleDegrees,
            float maxStepHeight,
            float maxDropHeight,
            float maxSurfaceAngleDeltaDegrees,
            float wallCostMultiplier,
            float preferredWallClearance,
            float verticalCostMultiplier,
            float turnRadius
        )
        {
            Mode = mode;
            Smoothing = smoothing;
            Radius = SanitizeNonNegative(radius, 0f);
            Height = SanitizeNonNegative(height, 0f);
            AreaMask = areaMask;
            AreaCosts = areaCosts;
            MinAreaCostMultiplier = areaCosts.ComputeMinAllowedMultiplier(areaMask);
            MaxSlopeAngleDegrees = SanitizeRange(maxSlopeAngleDegrees, 0f, 89f, 45f);
            MaxStepHeight = SanitizeNonNegative(maxStepHeight, 0f);
            MaxDropHeight = SanitizeNonNegative(maxDropHeight, 0f);
            MaxSurfaceAngleDeltaDegrees = SanitizeRange(maxSurfaceAngleDeltaDegrees, 0f, 180f, 95f);
            WallCostMultiplier = SanitizeRange(wallCostMultiplier, 0.01f, 100f, 1f);
            PreferredWallClearance = SanitizeNonNegative(preferredWallClearance, 0f);
            VerticalCostMultiplier = SanitizeRange(verticalCostMultiplier, 0.01f, 100f, 1f);
            TurnRadius = SanitizeNonNegative(turnRadius, 0f);
        }

        public static AgentProfile Ground(
            float radius = 0.4f,
            float height = 1.8f,
            float maxSlopeAngleDegrees = 45f,
            float maxStepHeight = 0.45f,
            float maxDropHeight = 2.0f,
            PathSmoothingMode smoothing = PathSmoothingMode.StringPull,
            uint areaMask = AllAreasMask,
            AreaCostTable areaCosts = default
        ) =>
            new(
                LocomotionMode.Ground,
                smoothing,
                radius,
                height,
                areaMask,
                areaCosts,
                maxSlopeAngleDegrees,
                maxStepHeight,
                maxDropHeight,
                0f,
                1f,
                0f,
                1f,
                0f
            );

        public static AgentProfile Surface(
            float radius = 0.3f,
            float maxSurfaceAngleDeltaDegrees = 95f,
            float wallCostMultiplier = 1.0f,
            PathSmoothingMode smoothing = PathSmoothingMode.StringPull,
            uint areaMask = AllAreasMask,
            AreaCostTable areaCosts = default
        ) =>
            new(
                LocomotionMode.Surface,
                smoothing,
                radius,
                0f,
                areaMask,
                areaCosts,
                0f,
                0f,
                0f,
                maxSurfaceAngleDeltaDegrees,
                wallCostMultiplier,
                0f,
                1f,
                0f
            );

        public static AgentProfile Air(
            float radius = 0.25f,
            float preferredWallClearance = 1.0f,
            float verticalCostMultiplier = 1.15f,
            float turnRadius = 0.5f,
            PathSmoothingMode smoothing = PathSmoothingMode.StringPullAndCurve,
            uint areaMask = AllAreasMask,
            AreaCostTable areaCosts = default
        ) =>
            new(
                LocomotionMode.Air,
                smoothing,
                radius,
                0f,
                areaMask,
                areaCosts,
                0f,
                0f,
                0f,
                0f,
                1f,
                preferredWallClearance,
                verticalCostMultiplier,
                turnRadius
            );

        public AgentProfile WithSmoothing(PathSmoothingMode smoothing) =>
            new(
                Mode,
                smoothing,
                Radius,
                Height,
                AreaMask,
                AreaCosts,
                MaxSlopeAngleDegrees,
                MaxStepHeight,
                MaxDropHeight,
                MaxSurfaceAngleDeltaDegrees,
                WallCostMultiplier,
                PreferredWallClearance,
                VerticalCostMultiplier,
                TurnRadius
            );

        public AgentProfile WithRadius(float radius) =>
            new(
                Mode,
                Smoothing,
                radius,
                Height,
                AreaMask,
                AreaCosts,
                MaxSlopeAngleDegrees,
                MaxStepHeight,
                MaxDropHeight,
                MaxSurfaceAngleDeltaDegrees,
                WallCostMultiplier,
                PreferredWallClearance,
                VerticalCostMultiplier,
                TurnRadius
            );

        public AgentProfile WithHeight(float height) =>
            new(
                Mode,
                Smoothing,
                Radius,
                height,
                AreaMask,
                AreaCosts,
                MaxSlopeAngleDegrees,
                MaxStepHeight,
                MaxDropHeight,
                MaxSurfaceAngleDeltaDegrees,
                WallCostMultiplier,
                PreferredWallClearance,
                VerticalCostMultiplier,
                TurnRadius
            );

        public AgentProfile WithSlope(float maxSlopeAngleDegrees) =>
            new(
                Mode,
                Smoothing,
                Radius,
                Height,
                AreaMask,
                AreaCosts,
                maxSlopeAngleDegrees,
                MaxStepHeight,
                MaxDropHeight,
                MaxSurfaceAngleDeltaDegrees,
                WallCostMultiplier,
                PreferredWallClearance,
                VerticalCostMultiplier,
                TurnRadius
            );

        public AgentProfile WithStepHeight(float maxStepHeight) =>
            new(
                Mode,
                Smoothing,
                Radius,
                Height,
                AreaMask,
                AreaCosts,
                MaxSlopeAngleDegrees,
                maxStepHeight,
                MaxDropHeight,
                MaxSurfaceAngleDeltaDegrees,
                WallCostMultiplier,
                PreferredWallClearance,
                VerticalCostMultiplier,
                TurnRadius
            );

        public AgentProfile WithDropHeight(float maxDropHeight) =>
            new(
                Mode,
                Smoothing,
                Radius,
                Height,
                AreaMask,
                AreaCosts,
                MaxSlopeAngleDegrees,
                MaxStepHeight,
                maxDropHeight,
                MaxSurfaceAngleDeltaDegrees,
                WallCostMultiplier,
                PreferredWallClearance,
                VerticalCostMultiplier,
                TurnRadius
            );

        public AgentProfile WithSurfaceAngleDelta(float maxSurfaceAngleDeltaDegrees) =>
            new(
                Mode,
                Smoothing,
                Radius,
                Height,
                AreaMask,
                AreaCosts,
                MaxSlopeAngleDegrees,
                MaxStepHeight,
                MaxDropHeight,
                maxSurfaceAngleDeltaDegrees,
                WallCostMultiplier,
                PreferredWallClearance,
                VerticalCostMultiplier,
                TurnRadius
            );

        public AgentProfile WithWallCost(float wallCostMultiplier) =>
            new(
                Mode,
                Smoothing,
                Radius,
                Height,
                AreaMask,
                AreaCosts,
                MaxSlopeAngleDegrees,
                MaxStepHeight,
                MaxDropHeight,
                MaxSurfaceAngleDeltaDegrees,
                wallCostMultiplier,
                PreferredWallClearance,
                VerticalCostMultiplier,
                TurnRadius
            );

        public AgentProfile WithWallClearance(float preferredWallClearance) =>
            new(
                Mode,
                Smoothing,
                Radius,
                Height,
                AreaMask,
                AreaCosts,
                MaxSlopeAngleDegrees,
                MaxStepHeight,
                MaxDropHeight,
                MaxSurfaceAngleDeltaDegrees,
                WallCostMultiplier,
                preferredWallClearance,
                VerticalCostMultiplier,
                TurnRadius
            );

        public AgentProfile WithVerticalCost(float verticalCostMultiplier) =>
            new(
                Mode,
                Smoothing,
                Radius,
                Height,
                AreaMask,
                AreaCosts,
                MaxSlopeAngleDegrees,
                MaxStepHeight,
                MaxDropHeight,
                MaxSurfaceAngleDeltaDegrees,
                WallCostMultiplier,
                PreferredWallClearance,
                verticalCostMultiplier,
                TurnRadius
            );

        public AgentProfile WithTurnRadius(float turnRadius) =>
            new(
                Mode,
                Smoothing,
                Radius,
                Height,
                AreaMask,
                AreaCosts,
                MaxSlopeAngleDegrees,
                MaxStepHeight,
                MaxDropHeight,
                MaxSurfaceAngleDeltaDegrees,
                WallCostMultiplier,
                PreferredWallClearance,
                VerticalCostMultiplier,
                turnRadius
            );

        public AgentProfile WithAreaCost(byte areaId, float costMultiplier) =>
            new(
                Mode,
                Smoothing,
                Radius,
                Height,
                AreaMask,
                AreaCosts.WithMultiplier(areaId, costMultiplier),
                MaxSlopeAngleDegrees,
                MaxStepHeight,
                MaxDropHeight,
                MaxSurfaceAngleDeltaDegrees,
                WallCostMultiplier,
                PreferredWallClearance,
                VerticalCostMultiplier,
                TurnRadius
            );

        public AgentProfile WithAreaCosts(in AreaCostTable areaCosts) =>
            new(
                Mode,
                Smoothing,
                Radius,
                Height,
                AreaMask,
                areaCosts,
                MaxSlopeAngleDegrees,
                MaxStepHeight,
                MaxDropHeight,
                MaxSurfaceAngleDeltaDegrees,
                WallCostMultiplier,
                PreferredWallClearance,
                VerticalCostMultiplier,
                TurnRadius
            );

        public AgentProfile WithAreaAllowed(byte areaId, bool allowed)
        {
            if (areaId >= AreaCostTable.AreaCount)
            {
                return this;
            }

            var bit = 1u << areaId;
            var nextMask = allowed ? (AreaMask | bit) : (AreaMask & ~bit);
            return new(
                Mode,
                Smoothing,
                Radius,
                Height,
                nextMask,
                AreaCosts,
                MaxSlopeAngleDegrees,
                MaxStepHeight,
                MaxDropHeight,
                MaxSurfaceAngleDeltaDegrees,
                WallCostMultiplier,
                PreferredWallClearance,
                VerticalCostMultiplier,
                TurnRadius
            );
        }

        public AgentProfile WithAreaMask(uint areaMask) =>
            new(
                Mode,
                Smoothing,
                Radius,
                Height,
                areaMask,
                AreaCosts,
                MaxSlopeAngleDegrees,
                MaxStepHeight,
                MaxDropHeight,
                MaxSurfaceAngleDeltaDegrees,
                WallCostMultiplier,
                PreferredWallClearance,
                VerticalCostMultiplier,
                TurnRadius
            );

        public bool AllowsArea(byte areaId) => areaId >= AreaCostTable.AreaCount || (AreaMask & (1u << areaId)) != 0u;

        public float GetAreaCostMultiplier(byte areaId) => AreaCosts.GetMultiplier(areaId);

        public bool Equals(AgentProfile other) =>
            Mode == other.Mode
            && Smoothing == other.Smoothing
            && Radius.Equals(other.Radius)
            && Height.Equals(other.Height)
            && AreaMask == other.AreaMask
            && AreaCosts.Equals(other.AreaCosts)
            && MaxSlopeAngleDegrees.Equals(other.MaxSlopeAngleDegrees)
            && MaxStepHeight.Equals(other.MaxStepHeight)
            && MaxDropHeight.Equals(other.MaxDropHeight)
            && MaxSurfaceAngleDeltaDegrees.Equals(other.MaxSurfaceAngleDeltaDegrees)
            && WallCostMultiplier.Equals(other.WallCostMultiplier)
            && PreferredWallClearance.Equals(other.PreferredWallClearance)
            && VerticalCostMultiplier.Equals(other.VerticalCostMultiplier)
            && TurnRadius.Equals(other.TurnRadius);

        public override bool Equals(object? obj) => obj is AgentProfile other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Mode);
            hash.Add(Smoothing);
            hash.Add(Radius);
            hash.Add(Height);
            hash.Add(AreaMask);
            hash.Add(AreaCosts);
            hash.Add(MaxSlopeAngleDegrees);
            hash.Add(MaxStepHeight);
            hash.Add(MaxDropHeight);
            hash.Add(MaxSurfaceAngleDeltaDegrees);
            hash.Add(WallCostMultiplier);
            hash.Add(PreferredWallClearance);
            hash.Add(VerticalCostMultiplier);
            hash.Add(TurnRadius);
            return hash.ToHashCode();
        }

        public static bool operator ==(AgentProfile left, AgentProfile right) => left.Equals(right);

        public static bool operator !=(AgentProfile left, AgentProfile right) => !left.Equals(right);

        private static float SanitizeNonNegative(float value, float fallback) =>
            float.IsFinite(value) ? MathF.Max(0f, value) : fallback;

        private static float SanitizeRange(float value, float min, float max, float fallback) =>
            float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
    }
}
