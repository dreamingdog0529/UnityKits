using System;
using UnityEngine;

namespace UnityKits.Movement
{
    public readonly struct GroundInfo : IEquatable<GroundInfo>
    {
        public GroundInfo(
            bool found,
            Vector3 point,
            Vector3 normal,
            GameObject gameObject,
            float slopeDegrees,
            bool isWalkable
        )
            : this(found, point, normal, gameObject, slopeDegrees, isWalkable, null) { }

        internal GroundInfo(
            bool found,
            Vector3 point,
            Vector3 normal,
            GameObject gameObject,
            float slopeDegrees,
            bool isWalkable,
            MovementSurface surface
        )
        {
            Found = found;
            Point = point;
            Normal = normal;
            GameObject = gameObject;
            SlopeDegrees = slopeDegrees;
            IsWalkable = isWalkable;
            Surface = surface;
        }

        public bool Found { get; }

        public Vector3 Point { get; }

        public Vector3 Normal { get; }

        public GameObject GameObject { get; }

        public float SlopeDegrees { get; }

        public bool IsWalkable { get; }

        internal MovementSurface Surface { get; }

        public static GroundInfo None => new GroundInfo(false, Vector3.zero, Vector3.up, null, 0f, false);

        public bool Equals(GroundInfo other)
        {
            return Found == other.Found
                && Point.Equals(other.Point)
                && Normal.Equals(other.Normal)
                && GameObject == other.GameObject
                && SlopeDegrees.Equals(other.SlopeDegrees)
                && IsWalkable == other.IsWalkable;
        }

        public override bool Equals(object obj)
        {
            return obj is GroundInfo other && Equals(other);
        }

        public override int GetHashCode()
        {
            var objectHash = GameObject != null ? GameObject.GetHashCode() : 0;
            return HashCode.Combine(Found, Point, Normal, objectHash, SlopeDegrees, IsWalkable);
        }

        public static bool operator ==(GroundInfo left, GroundInfo right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(GroundInfo left, GroundInfo right)
        {
            return !left.Equals(right);
        }
    }
}
