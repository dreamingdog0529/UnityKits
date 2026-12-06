using System;
using Unity.Mathematics;

namespace UnityKits.Pathfinding
{
    public readonly struct PathWaypoint : IEquatable<PathWaypoint>
    {
        public readonly float3 Position;
        public readonly float3 SurfaceNormal;
        public readonly byte AreaId;

        public PathWaypoint(float3 position, float3 surfaceNormal, byte areaId = 0)
        {
            Position = position;
            SurfaceNormal = surfaceNormal;
            AreaId = areaId;
        }

        public bool Equals(PathWaypoint other) => Position.Equals(other.Position) && SurfaceNormal.Equals(other.SurfaceNormal) && AreaId == other.AreaId;

        public override bool Equals(object obj) => obj is PathWaypoint other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Position, SurfaceNormal, AreaId);

        public static bool operator ==(PathWaypoint left, PathWaypoint right) => left.Equals(right);

        public static bool operator !=(PathWaypoint left, PathWaypoint right) => !left.Equals(right);
    }
}
