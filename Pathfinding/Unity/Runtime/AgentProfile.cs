using System;
using Unity.Collections;
using Unity.Mathematics;

namespace UnityKits.Pathfinding
{
    public readonly struct AgentProfile : IEquatable<AgentProfile>
    {
        public const uint AllAreasMask = uint.MaxValue;
        public const byte DefaultAreaCostTenths = 10;

        public readonly LocomotionMode Mode;
        public readonly PathSmoothingMode Smoothing;
        public readonly float Radius;
        public readonly float Height;
        public readonly uint AreaMask;
        public readonly FixedList32Bytes<byte> AreaCostMultipliers;
        public readonly float MaxSlopeAngleDegrees;
        public readonly float MaxStepHeight;
        public readonly float MaxDropHeight;
        public readonly float MaxSurfaceAngleDeltaDegrees;
        public readonly float WallCostMultiplier;
        public readonly float PreferredWallClearance;
        public readonly float VerticalCostMultiplier;
        public readonly float TurnRadius;

        public AgentProfile(LocomotionMode mode, PathSmoothingMode smoothing, float radius, float height, uint areaMask, FixedList32Bytes<byte> areaCostMultipliers, float maxSlopeAngleDegrees, float maxStepHeight, float maxDropHeight, float maxSurfaceAngleDeltaDegrees, float wallCostMultiplier, float preferredWallClearance, float verticalCostMultiplier, float turnRadius)
        {
            Mode = mode;
            Smoothing = smoothing;
            Radius = SanitizeNonNegative(radius, 0f);
            Height = SanitizeNonNegative(height, 0f);
            AreaMask = areaMask;
            AreaCostMultipliers = areaCostMultipliers;
            MaxSlopeAngleDegrees = SanitizeRange(maxSlopeAngleDegrees, 0f, 89f, 45f);
            MaxStepHeight = SanitizeNonNegative(maxStepHeight, 0f);
            MaxDropHeight = SanitizeNonNegative(maxDropHeight, 0f);
            MaxSurfaceAngleDeltaDegrees = SanitizeRange(maxSurfaceAngleDeltaDegrees, 0f, 180f, 95f);
            WallCostMultiplier = SanitizeRange(wallCostMultiplier, 0.01f, 100f, 1f);
            PreferredWallClearance = SanitizeNonNegative(preferredWallClearance, 0f);
            VerticalCostMultiplier = SanitizeRange(verticalCostMultiplier, 0.01f, 100f, 1f);
            TurnRadius = SanitizeNonNegative(turnRadius, 0f);
        }

        public static AgentProfile CreateGround(float radius = 0.4f, float height = 1.8f, float maxSlopeAngleDegrees = 45f, float maxStepHeight = 0.45f, float maxDropHeight = 2.0f, PathSmoothingMode smoothing = PathSmoothingMode.StringPull, uint areaMask = AllAreasMask) => new(LocomotionMode.Ground, smoothing, radius, height, areaMask, default, maxSlopeAngleDegrees, maxStepHeight, maxDropHeight, 0f, 1f, 0f, 1f, 0f);

        public static AgentProfile CreateSurface(float radius = 0.3f, float maxSurfaceAngleDeltaDegrees = 95f, float wallCostMultiplier = 1.0f, PathSmoothingMode smoothing = PathSmoothingMode.StringPull, uint areaMask = AllAreasMask) => new(LocomotionMode.Surface, smoothing, radius, 0f, areaMask, default, 0f, 0f, 0f, maxSurfaceAngleDeltaDegrees, wallCostMultiplier, 0f, 1f, 0f);

        public static AgentProfile CreateAir(float radius = 0.25f, float preferredWallClearance = 1.0f, float verticalCostMultiplier = 1.15f, float turnRadius = 0.5f, PathSmoothingMode smoothing = PathSmoothingMode.StringPullAndCurve, uint areaMask = AllAreasMask) => new(LocomotionMode.Air, smoothing, radius, 0f, areaMask, default, 0f, 0f, 0f, 0f, 1f, preferredWallClearance, verticalCostMultiplier, turnRadius);

        public bool AllowsArea(byte areaId) => areaId >= 32 || (AreaMask & (1u << areaId)) != 0u;

        public float GetAreaCostMultiplier(byte areaId)
        {
            if (areaId < AreaCostMultipliers.Length && AreaCostMultipliers[areaId] > 0)
            {
                return AreaCostMultipliers[areaId] * 0.1f;
            }

            return 1.0f;
        }

        public bool Equals(AgentProfile other)
        {
            if (Mode != other.Mode || Smoothing != other.Smoothing || !Radius.Equals(other.Radius) || !Height.Equals(other.Height) || AreaMask != other.AreaMask || !MaxSlopeAngleDegrees.Equals(other.MaxSlopeAngleDegrees) || !MaxStepHeight.Equals(other.MaxStepHeight) || !MaxDropHeight.Equals(other.MaxDropHeight) || !MaxSurfaceAngleDeltaDegrees.Equals(other.MaxSurfaceAngleDeltaDegrees) || !WallCostMultiplier.Equals(other.WallCostMultiplier) || !PreferredWallClearance.Equals(other.PreferredWallClearance) || !VerticalCostMultiplier.Equals(other.VerticalCostMultiplier) || !TurnRadius.Equals(other.TurnRadius) || AreaCostMultipliers.Length != other.AreaCostMultipliers.Length)
            {
                return false;
            }

            for (var i = 0; i < AreaCostMultipliers.Length; i++)
            {
                if (AreaCostMultipliers[i] != other.AreaCostMultipliers[i])
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object obj) => obj is AgentProfile other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Mode);
            hash.Add(Smoothing);
            hash.Add(Radius);
            hash.Add(Height);
            hash.Add(AreaMask);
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
