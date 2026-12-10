using System.Runtime.CompilerServices;
using Godot;

namespace UnityKits.Pathfinding.Godot
{
    /// <summary>
    /// <see cref="UnityKits.Pathfinding"/> のエンジン非依存数学型・値型と Godot 数学型の相互変換拡張。
    /// </summary>
    public static class NavMathGodotExtensions
    {
        private const float HalfFactor = 0.5f;

        /// <summary><see cref="NavVec3"/> を <see cref="Vector3"/> へ変換する。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector3 ToGodotVector3(this NavVec3 v) => new(v.X, v.Y, v.Z);

        /// <summary><see cref="Vector3"/> を <see cref="NavVec3"/> へ変換する。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 ToNavVec3(this Vector3 v) => new(v.X, v.Y, v.Z);

        /// <summary><see cref="NavInt3"/> を <see cref="Vector3I"/> へ変換する。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector3I ToGodotVector3I(this NavInt3 v) => new(v.X, v.Y, v.Z);

        /// <summary><see cref="Vector3I"/> を <see cref="NavInt3"/> へ変換する。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavInt3 ToNavInt3(this Vector3I v) => new(v.X, v.Y, v.Z);

        /// <summary><see cref="NavQuat"/> を <see cref="Quaternion"/> へ変換する。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Quaternion ToGodotQuaternion(this NavQuat q) => new(q.X, q.Y, q.Z, q.W);

        /// <summary><see cref="Quaternion"/> を <see cref="NavQuat"/> へ変換する。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavQuat ToNavQuat(this Quaternion q) => new(q.X, q.Y, q.Z, q.W);

        /// <summary><see cref="NavBounds"/> を <see cref="Aabb"/> へ変換する。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Aabb ToGodotAabb(this NavBounds bounds) =>
            new(bounds.Min.ToGodotVector3(), bounds.Size.ToGodotVector3());

        /// <summary><see cref="Aabb"/> を <see cref="NavBounds"/> へ変換する。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavBounds ToNavBounds(this Aabb aabb)
        {
            var abs = aabb.Abs();
            var center = abs.Position + (abs.Size * HalfFactor);
            return new NavBounds(center.ToNavVec3(), abs.Size.ToNavVec3());
        }

        /// <summary><see cref="PathWaypoint.Position"/> を <see cref="Vector3"/> として取得する。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector3 ToGodotPosition(this PathWaypoint waypoint) => waypoint.Position.ToGodotVector3();

        /// <summary><see cref="PathWaypoint.SurfaceNormal"/> を <see cref="Vector3"/> として取得する。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector3 ToGodotSurfaceNormal(this PathWaypoint waypoint) =>
            waypoint.SurfaceNormal.ToGodotVector3();
    }
}
