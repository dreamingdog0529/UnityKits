using System;

namespace UnityKits.Pathfinding
{
    public readonly struct PathWaypoint : IEquatable<PathWaypoint>
    {
        public NavVec3 Position { get; }
        public NavVec3 SurfaceNormal { get; }
        public byte AreaId { get; }

        public PathWaypoint(NavVec3 position, NavVec3 surfaceNormal, byte areaId = 0)
        {
            Position = position;
            SurfaceNormal = surfaceNormal;
            AreaId = areaId;
        }

        public bool Equals(PathWaypoint other) =>
            Position.Equals(other.Position) && SurfaceNormal.Equals(other.SurfaceNormal) && AreaId == other.AreaId;

        public override bool Equals(object? obj) => obj is PathWaypoint other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Position, SurfaceNormal, AreaId);

        public static bool operator ==(PathWaypoint left, PathWaypoint right) => left.Equals(right);

        public static bool operator !=(PathWaypoint left, PathWaypoint right) => !left.Equals(right);
    }
}
