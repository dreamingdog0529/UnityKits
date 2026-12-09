using System;

namespace UnityKits.Pathfinding
{
    public readonly struct AvoidanceAgentDescriptor : IEquatable<AvoidanceAgentDescriptor>
    {
        public const byte DefaultPriority = 50;
        public const uint AllLayersMask = uint.MaxValue;

        public NavVec3 Position { get; }
        public NavVec3 CurrentVelocity { get; }
        public NavVec3 PreferredVelocity { get; }
        public float Radius { get; }
        public float Height { get; }
        public float MaxSpeed { get; }
        public float TimeHorizon { get; }
        public float NeighborDistance { get; }
        public int MaxNeighbors { get; }
        public byte Priority { get; }
        public uint LayerMask { get; }
        public uint AreaMask { get; }
        public LocomotionMode Mode { get; }
        public NavVec3 SurfaceNormal { get; }
        public AvoidanceQuality Quality { get; }

        public AvoidanceAgentDescriptor(
            NavVec3 position,
            NavVec3 currentVelocity,
            NavVec3 preferredVelocity,
            float radius = 0.4f,
            float height = 1.8f,
            float maxSpeed = 5.0f,
            float timeHorizon = 1.5f,
            float neighborDistance = 4.0f,
            int maxNeighbors = 12,
            byte priority = DefaultPriority,
            uint layerMask = AllLayersMask,
            uint areaMask = AgentProfile.AllAreasMask,
            LocomotionMode mode = LocomotionMode.Ground,
            NavVec3 surfaceNormal = default,
            AvoidanceQuality quality = AvoidanceQuality.FullOrca
        )
        {
            Position = SanitizeVec3(position);
            CurrentVelocity = SanitizeVec3(currentVelocity);
            PreferredVelocity = SanitizeVec3(preferredVelocity);
            Radius = float.IsFinite(radius) ? MathF.Max(0.05f, radius) : 0.4f;
            Height = float.IsFinite(height) ? MathF.Max(0.1f, height) : 1.8f;
            MaxSpeed = float.IsFinite(maxSpeed) ? MathF.Max(0f, maxSpeed) : 5.0f;
            TimeHorizon = float.IsFinite(timeHorizon) ? MathF.Max(0.1f, timeHorizon) : 1.5f;
            NeighborDistance = float.IsFinite(neighborDistance)
                ? MathF.Max(Radius * 2f, neighborDistance)
                : MathF.Max(Radius * 2f, 4.0f);
            MaxNeighbors = Math.Clamp(maxNeighbors, 1, 24);
            Priority = (byte)Math.Clamp((int)priority, 0, 99);
            LayerMask = layerMask;
            AreaMask = areaMask;
            Mode = mode;
            SurfaceNormal =
                surfaceNormal.LengthSquared > 1e-4f ? NavVec3.NormalizeSafe(surfaceNormal, NavVec3.Up) : NavVec3.Up;
            Quality = quality;
        }

        public static AvoidanceAgentDescriptor Create(
            NavVec3 position,
            NavVec3 preferredVelocity = default,
            LocomotionMode mode = LocomotionMode.Ground
        ) => new(position, NavVec3.Zero, preferredVelocity, mode: mode);

        public AvoidanceAgentDescriptor WithVelocity(NavVec3 currentVelocity, NavVec3 preferredVelocity) =>
            new(
                Position,
                currentVelocity,
                preferredVelocity,
                Radius,
                Height,
                MaxSpeed,
                TimeHorizon,
                NeighborDistance,
                MaxNeighbors,
                Priority,
                LayerMask,
                AreaMask,
                Mode,
                SurfaceNormal,
                Quality
            );

        public AvoidanceAgentDescriptor WithRadius(float radius) =>
            new(
                Position,
                CurrentVelocity,
                PreferredVelocity,
                radius,
                Height,
                MaxSpeed,
                TimeHorizon,
                NeighborDistance,
                MaxNeighbors,
                Priority,
                LayerMask,
                AreaMask,
                Mode,
                SurfaceNormal,
                Quality
            );

        public AvoidanceAgentDescriptor WithHeight(float height) =>
            new(
                Position,
                CurrentVelocity,
                PreferredVelocity,
                Radius,
                height,
                MaxSpeed,
                TimeHorizon,
                NeighborDistance,
                MaxNeighbors,
                Priority,
                LayerMask,
                AreaMask,
                Mode,
                SurfaceNormal,
                Quality
            );

        public AvoidanceAgentDescriptor WithMaxSpeed(float maxSpeed) =>
            new(
                Position,
                CurrentVelocity,
                PreferredVelocity,
                Radius,
                Height,
                maxSpeed,
                TimeHorizon,
                NeighborDistance,
                MaxNeighbors,
                Priority,
                LayerMask,
                AreaMask,
                Mode,
                SurfaceNormal,
                Quality
            );

        public AvoidanceAgentDescriptor WithTimeHorizon(float timeHorizon) =>
            new(
                Position,
                CurrentVelocity,
                PreferredVelocity,
                Radius,
                Height,
                MaxSpeed,
                timeHorizon,
                NeighborDistance,
                MaxNeighbors,
                Priority,
                LayerMask,
                AreaMask,
                Mode,
                SurfaceNormal,
                Quality
            );

        public AvoidanceAgentDescriptor WithNeighborDistance(float neighborDistance) =>
            new(
                Position,
                CurrentVelocity,
                PreferredVelocity,
                Radius,
                Height,
                MaxSpeed,
                TimeHorizon,
                neighborDistance,
                MaxNeighbors,
                Priority,
                LayerMask,
                AreaMask,
                Mode,
                SurfaceNormal,
                Quality
            );

        public AvoidanceAgentDescriptor WithMaxNeighbors(int maxNeighbors) =>
            new(
                Position,
                CurrentVelocity,
                PreferredVelocity,
                Radius,
                Height,
                MaxSpeed,
                TimeHorizon,
                NeighborDistance,
                maxNeighbors,
                Priority,
                LayerMask,
                AreaMask,
                Mode,
                SurfaceNormal,
                Quality
            );

        public AvoidanceAgentDescriptor WithPriority(byte priority) =>
            new(
                Position,
                CurrentVelocity,
                PreferredVelocity,
                Radius,
                Height,
                MaxSpeed,
                TimeHorizon,
                NeighborDistance,
                MaxNeighbors,
                priority,
                LayerMask,
                AreaMask,
                Mode,
                SurfaceNormal,
                Quality
            );

        public AvoidanceAgentDescriptor WithLayerMask(uint layerMask) =>
            new(
                Position,
                CurrentVelocity,
                PreferredVelocity,
                Radius,
                Height,
                MaxSpeed,
                TimeHorizon,
                NeighborDistance,
                MaxNeighbors,
                Priority,
                layerMask,
                AreaMask,
                Mode,
                SurfaceNormal,
                Quality
            );

        public AvoidanceAgentDescriptor WithAreaMask(uint areaMask) =>
            new(
                Position,
                CurrentVelocity,
                PreferredVelocity,
                Radius,
                Height,
                MaxSpeed,
                TimeHorizon,
                NeighborDistance,
                MaxNeighbors,
                Priority,
                LayerMask,
                areaMask,
                Mode,
                SurfaceNormal,
                Quality
            );

        public AvoidanceAgentDescriptor WithSurfaceNormal(NavVec3 surfaceNormal) =>
            new(
                Position,
                CurrentVelocity,
                PreferredVelocity,
                Radius,
                Height,
                MaxSpeed,
                TimeHorizon,
                NeighborDistance,
                MaxNeighbors,
                Priority,
                LayerMask,
                AreaMask,
                Mode,
                surfaceNormal,
                Quality
            );

        public AvoidanceAgentDescriptor WithQuality(AvoidanceQuality quality) =>
            new(
                Position,
                CurrentVelocity,
                PreferredVelocity,
                Radius,
                Height,
                MaxSpeed,
                TimeHorizon,
                NeighborDistance,
                MaxNeighbors,
                Priority,
                LayerMask,
                AreaMask,
                Mode,
                SurfaceNormal,
                quality
            );

        public bool Equals(AvoidanceAgentDescriptor other) =>
            Position.Equals(other.Position)
            && CurrentVelocity.Equals(other.CurrentVelocity)
            && PreferredVelocity.Equals(other.PreferredVelocity)
            && Radius.Equals(other.Radius)
            && Height.Equals(other.Height)
            && MaxSpeed.Equals(other.MaxSpeed)
            && TimeHorizon.Equals(other.TimeHorizon)
            && NeighborDistance.Equals(other.NeighborDistance)
            && MaxNeighbors == other.MaxNeighbors
            && Priority == other.Priority
            && LayerMask == other.LayerMask
            && AreaMask == other.AreaMask
            && Mode == other.Mode
            && SurfaceNormal.Equals(other.SurfaceNormal)
            && Quality == other.Quality;

        public override bool Equals(object? obj) => obj is AvoidanceAgentDescriptor other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Position);
            hash.Add(CurrentVelocity);
            hash.Add(PreferredVelocity);
            hash.Add(Radius);
            hash.Add(Height);
            hash.Add(MaxSpeed);
            hash.Add(TimeHorizon);
            hash.Add(NeighborDistance);
            hash.Add(MaxNeighbors);
            hash.Add(Priority);
            hash.Add(LayerMask);
            hash.Add(AreaMask);
            hash.Add(Mode);
            hash.Add(SurfaceNormal);
            hash.Add(Quality);
            return hash.ToHashCode();
        }

        public static bool operator ==(AvoidanceAgentDescriptor left, AvoidanceAgentDescriptor right) =>
            left.Equals(right);

        public static bool operator !=(AvoidanceAgentDescriptor left, AvoidanceAgentDescriptor right) =>
            !left.Equals(right);

        private static NavVec3 SanitizeVec3(NavVec3 v) =>
            new(float.IsFinite(v.X) ? v.X : 0f, float.IsFinite(v.Y) ? v.Y : 0f, float.IsFinite(v.Z) ? v.Z : 0f);
    }
}
