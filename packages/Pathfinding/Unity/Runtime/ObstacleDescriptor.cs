using System;

namespace UnityKits.Pathfinding
{
    public readonly struct ObstacleDescriptor : IEquatable<ObstacleDescriptor>
    {
        public ObstacleShape Shape { get; }
        public NavVec3 Center { get; }
        public NavQuat Rotation { get; }
        public NavVec3 HalfExtents { get; }
        public float Radius { get; }
        public float Height { get; }
        public byte AreaId { get; }
        public bool IsBlocking { get; }

        public ObstacleDescriptor(
            ObstacleShape shape,
            NavVec3 center,
            NavQuat rotation,
            NavVec3 halfExtents,
            float radius,
            float height,
            byte areaId = 0,
            bool isBlocking = true
        )
        {
            Shape = shape;
            Center = SanitizeVec3(center);
            Rotation = NavQuat.NormalizeSafe(rotation);
            HalfExtents = SanitizeNonNegativeVec3(halfExtents);
            Radius = float.IsFinite(radius) ? MathF.Max(0f, radius) : 0f;
            Height = float.IsFinite(height) ? MathF.Max(0f, height) : 0f;
            AreaId = areaId;
            IsBlocking = isBlocking;
        }

        public static ObstacleDescriptor Box(
            NavVec3 center,
            NavVec3 halfExtents,
            NavQuat rotation = default,
            byte areaId = 0,
            bool isBlocking = true
        ) => new(ObstacleShape.Box, center, rotation, halfExtents, 0f, 0f, areaId, isBlocking);

        public static ObstacleDescriptor Sphere(
            NavVec3 center,
            float radius,
            byte areaId = 0,
            bool isBlocking = true
        ) => new(ObstacleShape.Sphere, center, NavQuat.Identity, NavVec3.Zero, radius, 0f, areaId, isBlocking);

        public static ObstacleDescriptor Capsule(
            NavVec3 center,
            float radius,
            float height,
            NavQuat rotation = default,
            byte areaId = 0,
            bool isBlocking = true
        ) => new(ObstacleShape.Capsule, center, rotation, NavVec3.Zero, radius, height, areaId, isBlocking);

        public ObstacleDescriptor WithCenter(NavVec3 center) =>
            new(Shape, center, Rotation, HalfExtents, Radius, Height, AreaId, IsBlocking);

        public ObstacleDescriptor WithRotation(NavQuat rotation) =>
            new(Shape, Center, rotation, HalfExtents, Radius, Height, AreaId, IsBlocking);

        public ObstacleDescriptor WithAreaId(byte areaId) =>
            new(Shape, Center, Rotation, HalfExtents, Radius, Height, areaId, IsBlocking);

        public ObstacleDescriptor WithBlocking(bool isBlocking) =>
            new(Shape, Center, Rotation, HalfExtents, Radius, Height, AreaId, isBlocking);

        public NavBounds ComputeWorldBounds()
        {
            switch (Shape)
            {
                case ObstacleShape.Sphere:
                    return new NavBounds(Center, new NavVec3(Radius * 2f));
                case ObstacleShape.Capsule:
                {
                    var halfSeg = MathF.Max(0f, Height * 0.5f - Radius);
                    var up = Rotation.Rotate(new NavVec3(0f, halfSeg, 0f));
                    var ext = NavVec3.Abs(up) + new NavVec3(Radius);
                    return new NavBounds(Center, ext * 2f);
                }
                default:
                {
                    var ax = NavVec3.Abs(Rotation.Rotate(new NavVec3(HalfExtents.X, 0f, 0f)));
                    var ay = NavVec3.Abs(Rotation.Rotate(new NavVec3(0f, HalfExtents.Y, 0f)));
                    var az = NavVec3.Abs(Rotation.Rotate(new NavVec3(0f, 0f, HalfExtents.Z)));
                    return new NavBounds(Center, (ax + ay + az) * 2f);
                }
            }
        }

        public bool ContainsPoint(NavVec3 worldPoint)
        {
            var local = Rotation.Inverse().Rotate(worldPoint - Center);
            switch (Shape)
            {
                case ObstacleShape.Sphere:
                    return local.LengthSquared <= Radius * Radius;
                case ObstacleShape.Capsule:
                {
                    var halfSeg = MathF.Max(0f, Height * 0.5f - Radius);
                    var clampedY = Math.Clamp(local.Y, -halfSeg, halfSeg);
                    var diff = local - new NavVec3(0f, clampedY, 0f);
                    return diff.LengthSquared <= Radius * Radius;
                }
                default:
                    return MathF.Abs(local.X) <= HalfExtents.X
                        && MathF.Abs(local.Y) <= HalfExtents.Y
                        && MathF.Abs(local.Z) <= HalfExtents.Z;
            }
        }

        public bool Equals(ObstacleDescriptor other) =>
            Shape == other.Shape
            && Center.Equals(other.Center)
            && Rotation.Equals(other.Rotation)
            && HalfExtents.Equals(other.HalfExtents)
            && Radius.Equals(other.Radius)
            && Height.Equals(other.Height)
            && AreaId == other.AreaId
            && IsBlocking == other.IsBlocking;

        public override bool Equals(object? obj) => obj is ObstacleDescriptor other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(Shape, Center, Rotation, HalfExtents, Radius, Height, AreaId, IsBlocking);

        public static bool operator ==(ObstacleDescriptor left, ObstacleDescriptor right) => left.Equals(right);

        public static bool operator !=(ObstacleDescriptor left, ObstacleDescriptor right) => !left.Equals(right);

        private static NavVec3 SanitizeVec3(NavVec3 v) =>
            new(float.IsFinite(v.X) ? v.X : 0f, float.IsFinite(v.Y) ? v.Y : 0f, float.IsFinite(v.Z) ? v.Z : 0f);

        private static NavVec3 SanitizeNonNegativeVec3(NavVec3 v) =>
            new(
                float.IsFinite(v.X) ? MathF.Max(0f, v.X) : 0f,
                float.IsFinite(v.Y) ? MathF.Max(0f, v.Y) : 0f,
                float.IsFinite(v.Z) ? MathF.Max(0f, v.Z) : 0f
            );
    }
}
