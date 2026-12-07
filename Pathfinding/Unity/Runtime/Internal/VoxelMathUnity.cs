using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace UnityKits.Pathfinding.Internal
{
    internal static class VoxelMathUnity
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int EncodeMorton(int3 local) => Morton3D.Encode(local.x, local.y, local.z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 DecodeMorton(int code)
        {
            var nav = Morton3D.DecodeNav(code);
            return new int3(nav.X, nav.Y, nav.Z);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte EncodeNormal(float3 normal) => NormalEncoding.Encode(normal.ToNavVec3());

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float3 DecodeNormal(byte encoded) => NormalEncoding.DecodeNav(encoded).ToFloat3();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 WorldToVoxel(float3 worldPos, float3 origin, float invVoxelSize) =>
            (int3)math.floor((worldPos - origin) * invVoxelSize);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float3 VoxelCenterToWorld(int3 voxelCoord, float3 origin, float voxelSize) =>
            origin + ((float3)voxelCoord + new float3(0.5f)) * voxelSize;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 VoxelToChunk(int3 voxelCoord) =>
            new(
                voxelCoord.x >> VoxelGridCoord.ChunkShift,
                voxelCoord.y >> VoxelGridCoord.ChunkShift,
                voxelCoord.z >> VoxelGridCoord.ChunkShift
            );

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 VoxelToLocal(int3 voxelCoord) =>
            new(
                voxelCoord.x & VoxelGridCoord.ChunkMask,
                voxelCoord.y & VoxelGridCoord.ChunkMask,
                voxelCoord.z & VoxelGridCoord.ChunkMask
            );

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 ChunkLocalToVoxel(int3 chunkCoord, int3 localCoord) =>
            new(
                (chunkCoord.x << VoxelGridCoord.ChunkShift) + localCoord.x,
                (chunkCoord.y << VoxelGridCoord.ChunkShift) + localCoord.y,
                (chunkCoord.z << VoxelGridCoord.ChunkShift) + localCoord.z
            );

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long PackKey(int3 coord) => VoxelGridCoord.PackKey(coord.x, coord.y, coord.z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 UnpackKey(long key)
        {
            var nav = VoxelGridCoord.UnpackKeyNav(key);
            return new int3(nav.X, nav.Y, nav.Z);
        }
    }
}
