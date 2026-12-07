using System;
using System.Runtime.CompilerServices;

namespace UnityKits.Pathfinding
{
    public readonly struct NavVec3 : IEquatable<NavVec3>
    {
        public static readonly NavVec3 Zero = new(0f, 0f, 0f);
        public static readonly NavVec3 One = new(1f, 1f, 1f);
        public static readonly NavVec3 Up = new(0f, 1f, 0f);

        public float X { get; }
        public float Y { get; }
        public float Z { get; }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public NavVec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public NavVec3(float scalar)
        {
            X = scalar;
            Y = scalar;
            Z = scalar;
        }

        public float LengthSquared
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => X * X + Y * Y + Z * Z;
        }

        public float Length
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => MathF.Sqrt(LengthSquared);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Dot(NavVec3 a, NavVec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Distance(NavVec3 a, NavVec3 b) => (a - b).Length;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float DistanceSquared(NavVec3 a, NavVec3 b) => (a - b).LengthSquared;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 Min(NavVec3 a, NavVec3 b) =>
            new(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Min(a.Z, b.Z));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 Max(NavVec3 a, NavVec3 b) =>
            new(MathF.Max(a.X, b.X), MathF.Max(a.Y, b.Y), MathF.Max(a.Z, b.Z));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 Abs(NavVec3 v) => new(MathF.Abs(v.X), MathF.Abs(v.Y), MathF.Abs(v.Z));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 NormalizeSafe(NavVec3 v, NavVec3 fallback = default)
        {
            var lenSq = v.LengthSquared;
            if (lenSq <= 1e-8f || !float.IsFinite(lenSq))
            {
                return fallback;
            }

            var inv = 1f / MathF.Sqrt(lenSq);
            return new NavVec3(v.X * inv, v.Y * inv, v.Z * inv);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 operator +(NavVec3 a, NavVec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 operator -(NavVec3 a, NavVec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 operator -(NavVec3 v) => new(-v.X, -v.Y, -v.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 operator *(NavVec3 v, float s) => new(v.X * s, v.Y * s, v.Z * s);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 operator *(float s, NavVec3 v) => new(v.X * s, v.Y * s, v.Z * s);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 operator /(NavVec3 v, float s) => new(v.X / s, v.Y / s, v.Z / s);

        public bool Equals(NavVec3 other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);

        public override bool Equals(object? obj) => obj is NavVec3 other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y, Z);

        public static bool operator ==(NavVec3 left, NavVec3 right) => left.Equals(right);

        public static bool operator !=(NavVec3 left, NavVec3 right) => !left.Equals(right);

        public override string ToString() => $"({X:F2}, {Y:F2}, {Z:F2})";
    }

    public readonly struct NavInt3 : IEquatable<NavInt3>
    {
        public static readonly NavInt3 Zero = new(0, 0, 0);
        public static readonly NavInt3 One = new(1, 1, 1);

        public int X { get; }
        public int Y { get; }
        public int Z { get; }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public NavInt3(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavInt3 Min(NavInt3 a, NavInt3 b) =>
            new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavInt3 Max(NavInt3 a, NavInt3 b) =>
            new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavInt3 operator +(NavInt3 a, NavInt3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavInt3 operator -(NavInt3 a, NavInt3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavInt3 operator *(NavInt3 v, int s) => new(v.X * s, v.Y * s, v.Z * s);

        public bool Equals(NavInt3 other) => X == other.X && Y == other.Y && Z == other.Z;

        public override bool Equals(object? obj) => obj is NavInt3 other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y, Z);

        public static bool operator ==(NavInt3 left, NavInt3 right) => left.Equals(right);

        public static bool operator !=(NavInt3 left, NavInt3 right) => !left.Equals(right);

        public override string ToString() => $"({X}, {Y}, {Z})";
    }

    public readonly struct NavQuat : IEquatable<NavQuat>
    {
        public static readonly NavQuat Identity = new(0f, 0f, 0f, 1f);

        public float X { get; }
        public float Y { get; }
        public float Z { get; }
        public float W { get; }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public NavQuat(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public float LengthSquared
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => X * X + Y * Y + Z * Z + W * W;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavQuat NormalizeSafe(NavQuat q)
        {
            var lenSq = q.LengthSquared;
            if (lenSq <= 1e-6f || !float.IsFinite(lenSq))
            {
                return Identity;
            }

            var inv = 1f / MathF.Sqrt(lenSq);
            return new NavQuat(q.X * inv, q.Y * inv, q.Z * inv, q.W * inv);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public NavQuat Inverse()
        {
            var lenSq = LengthSquared;
            if (lenSq <= 1e-6f)
            {
                return Identity;
            }

            var inv = 1f / lenSq;
            return new NavQuat(-X * inv, -Y * inv, -Z * inv, W * inv);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public NavVec3 Rotate(NavVec3 v)
        {
            var tx = 2f * (Y * v.Z - Z * v.Y);
            var ty = 2f * (Z * v.X - X * v.Z);
            var tz = 2f * (X * v.Y - Y * v.X);
            return new NavVec3(
                v.X + W * tx + (Y * tz - Z * ty),
                v.Y + W * ty + (Z * tx - X * tz),
                v.Z + W * tz + (X * ty - Y * tx)
            );
        }

        public bool Equals(NavQuat other) =>
            X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z) && W.Equals(other.W);

        public override bool Equals(object? obj) => obj is NavQuat other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y, Z, W);

        public static bool operator ==(NavQuat left, NavQuat right) => left.Equals(right);

        public static bool operator !=(NavQuat left, NavQuat right) => !left.Equals(right);
    }

    public readonly struct NavBounds : IEquatable<NavBounds>
    {
        public NavVec3 Center { get; }
        public NavVec3 Extents { get; }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public NavBounds(NavVec3 center, NavVec3 size)
        {
            Center = center;
            Extents = NavVec3.Max(NavVec3.Zero, size * 0.5f);
        }

        public NavVec3 Size => Extents * 2f;
        public NavVec3 Min => Center - Extents;
        public NavVec3 Max => Center + Extents;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavBounds FromMinMax(NavVec3 min, NavVec3 max)
        {
            var clampedMax = NavVec3.Max(min, max);
            return new NavBounds((min + clampedMax) * 0.5f, clampedMax - min);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Intersects(NavBounds other)
        {
            var aMin = Min;
            var aMax = Max;
            var bMin = other.Min;
            var bMax = other.Max;
            return aMin.X <= bMax.X
                && aMax.X >= bMin.X
                && aMin.Y <= bMax.Y
                && aMax.Y >= bMin.Y
                && aMin.Z <= bMax.Z
                && aMax.Z >= bMin.Z;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Contains(NavVec3 point)
        {
            var min = Min;
            var max = Max;
            return point.X >= min.X
                && point.X <= max.X
                && point.Y >= min.Y
                && point.Y <= max.Y
                && point.Z >= min.Z
                && point.Z <= max.Z;
        }

        public bool Equals(NavBounds other) => Center.Equals(other.Center) && Extents.Equals(other.Extents);

        public override bool Equals(object? obj) => obj is NavBounds other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Center, Extents);

        public static bool operator ==(NavBounds left, NavBounds right) => left.Equals(right);

        public static bool operator !=(NavBounds left, NavBounds right) => !left.Equals(right);
    }
}
