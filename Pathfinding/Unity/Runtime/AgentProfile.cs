using System;
using Unity.Mathematics;

namespace UnityKits.Pathfinding
{
    public readonly struct AgentProfile : IEquatable<AgentProfile>
    {
        public const uint AllAreasMask = uint.MaxValue;

        public readonly LocomotionMode Mode;
        public readonly PathSmoothingMode Smoothing;
        public readonly float Radius;
        public readonly float Height;
        public readonly uint AreaMask;
        public readonly AreaCostTable AreaCosts;
        public readonly float MinAreaCostMultiplier;
        public readonly float MaxSlopeAngleDegrees;
        public readonly float MaxStepHeight;
        public readonly float MaxDropHeight;
        public readonly float MaxSurfaceAngleDeltaDegrees;
        public readonly float WallCostMultiplier;
        public readonly float PreferredWallClearance;
        public readonly float VerticalCostMultiplier;
        public readonly float TurnRadius;

        public AgentProfile(LocomotionMode mode, PathSmoothingMode smoothing, float radius, float height, uint areaMask, AreaCostTable areaCosts, float maxSlopeAngleDegrees, float maxStepHeight, float maxDropHeight, float maxSurfaceAngleDeltaDegrees, float wallCostMultiplier, float preferredWallClearance, float verticalCostMultiplier, float turnRadius)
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

        public static AgentProfile CreateGround(float radius = 0.4f, float height = 1.8f, float maxSlopeAngleDegrees = 45f, float maxStepHeight = 0.45f, float maxDropHeight = 2.0f, PathSmoothingMode smoothing = PathSmoothingMode.StringPull, uint areaMask = AllAreasMask, AreaCostTable areaCosts = default) => new(LocomotionMode.Ground, smoothing, radius, height, areaMask, areaCosts, maxSlopeAngleDegrees, maxStepHeight, maxDropHeight, 0f, 1f, 0f, 1f, 0f);

        public static AgentProfile CreateSurface(float radius = 0.3f, float maxSurfaceAngleDeltaDegrees = 95f, float wallCostMultiplier = 1.0f, PathSmoothingMode smoothing = PathSmoothingMode.StringPull, uint areaMask = AllAreasMask, AreaCostTable areaCosts = default) => new(LocomotionMode.Surface, smoothing, radius, 0f, areaMask, areaCosts, 0f, 0f, 0f, maxSurfaceAngleDeltaDegrees, wallCostMultiplier, 0f, 1f, 0f);

        public static AgentProfile CreateAir(float radius = 0.25f, float preferredWallClearance = 1.0f, float verticalCostMultiplier = 1.15f, float turnRadius = 0.5f, PathSmoothingMode smoothing = PathSmoothingMode.StringPullAndCurve, uint areaMask = AllAreasMask, AreaCostTable areaCosts = default) => new(LocomotionMode.Air, smoothing, radius, 0f, areaMask, areaCosts, 0f, 0f, 0f, 0f, 1f, preferredWallClearance, verticalCostMultiplier, turnRadius);

        public AgentProfile WithAreaCost(byte areaId, float costMultiplier) => new(Mode, Smoothing, Radius, Height, AreaMask, AreaCosts.WithMultiplier(areaId, costMultiplier), MaxSlopeAngleDegrees, MaxStepHeight, MaxDropHeight, MaxSurfaceAngleDeltaDegrees, WallCostMultiplier, PreferredWallClearance, VerticalCostMultiplier, TurnRadius);

        public AgentProfile WithAreaCosts(in AreaCostTable areaCosts) => new(Mode, Smoothing, Radius, Height, AreaMask, areaCosts, MaxSlopeAngleDegrees, MaxStepHeight, MaxDropHeight, MaxSurfaceAngleDeltaDegrees, WallCostMultiplier, PreferredWallClearance, VerticalCostMultiplier, TurnRadius);

        public AgentProfile WithAreaAllowed(byte areaId, bool allowed)
        {
            if (areaId >= AreaCostTable.AreaCount)
            {
                return this;
            }

            var bit = 1u << areaId;
            var nextMask = allowed ? (AreaMask | bit) : (AreaMask & ~bit);
            return new(Mode, Smoothing, Radius, Height, nextMask, AreaCosts, MaxSlopeAngleDegrees, MaxStepHeight, MaxDropHeight, MaxSurfaceAngleDeltaDegrees, WallCostMultiplier, PreferredWallClearance, VerticalCostMultiplier, TurnRadius);
        }

        public AgentProfile WithAreaMask(uint areaMask) => new(Mode, Smoothing, Radius, Height, areaMask, AreaCosts, MaxSlopeAngleDegrees, MaxStepHeight, MaxDropHeight, MaxSurfaceAngleDeltaDegrees, WallCostMultiplier, PreferredWallClearance, VerticalCostMultiplier, TurnRadius);

        public bool AllowsArea(byte areaId) => areaId >= AreaCostTable.AreaCount || (AreaMask & (1u << areaId)) != 0u;

        public float GetAreaCostMultiplier(byte areaId) => AreaCosts.GetMultiplier(areaId);

        public bool Equals(AgentProfile other) => Mode == other.Mode && Smoothing == other.Smoothing && Radius.Equals(other.Radius) && Height.Equals(other.Height) && AreaMask == other.AreaMask && AreaCosts.Equals(other.AreaCosts) && MaxSlopeAngleDegrees.Equals(other.MaxSlopeAngleDegrees) && MaxStepHeight.Equals(other.MaxStepHeight) && MaxDropHeight.Equals(other.MaxDropHeight) && MaxSurfaceAngleDeltaDegrees.Equals(other.MaxSurfaceAngleDeltaDegrees) && WallCostMultiplier.Equals(other.WallCostMultiplier) && PreferredWallClearance.Equals(other.PreferredWallClearance) && VerticalCostMultiplier.Equals(other.VerticalCostMultiplier) && TurnRadius.Equals(other.TurnRadius);

        public override bool Equals(object obj) => obj is AgentProfile other && Equals(other);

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

        private static float SanitizeNonNegative(float value, float fallback) => math.isfinite(value) ? math.max(0f, value) : fallback;

        private static float SanitizeRange(float value, float min, float max, float fallback) => math.isfinite(value) ? math.clamp(value, min, max) : fallback;
    }
}
