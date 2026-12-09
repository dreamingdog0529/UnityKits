using System.Runtime.CompilerServices;
using Unity.Mathematics;
using UnityEngine;

namespace UnityKits.Pathfinding
{
    public static class NavMathUnityExtensions
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float3 ToFloat3(this NavVec3 v) => new(v.X, v.Y, v.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 ToNavVec3(this float3 v) => new(v.x, v.y, v.z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector3 ToVector3(this NavVec3 v) => new(v.X, v.Y, v.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 ToNavVec3(this Vector3 v) => new(v.x, v.y, v.z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 ToInt3(this NavInt3 v) => new(v.X, v.Y, v.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavInt3 ToNavInt3(this int3 v) => new(v.x, v.y, v.z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector3Int ToVector3Int(this NavInt3 v) => new(v.X, v.Y, v.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavInt3 ToNavInt3(this Vector3Int v) => new(v.x, v.y, v.z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static quaternion ToQuaternion(this NavQuat q) => new(q.X, q.Y, q.Z, q.W);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavQuat ToNavQuat(this quaternion q) => new(q.value.x, q.value.y, q.value.z, q.value.w);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Quaternion ToUnityQuaternion(this NavQuat q) => new(q.X, q.Y, q.Z, q.W);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavQuat ToNavQuat(this Quaternion q) => new(q.x, q.y, q.z, q.w);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Bounds ToBounds(this NavBounds b) => new(b.Center.ToVector3(), b.Size.ToVector3());

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavBounds ToNavBounds(this Bounds b) => new(b.center.ToNavVec3(), b.size.ToNavVec3());
    }
}
