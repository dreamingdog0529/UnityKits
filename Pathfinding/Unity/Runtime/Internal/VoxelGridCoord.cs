using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace UnityKits.Pathfinding.Internal
{
    internal static class VoxelGridCoord
    {
        public const int ChunkSize = 16;
        public const int ChunkShift = 4;
        public const int ChunkMask = 15;
        public const int VoxelsPerChunk = ChunkSize * ChunkSize * ChunkSize;

        private const int AxisBits = 21;
        private const int AxisBias = 1 << (AxisBits - 1);
        private const long AxisMask = (1L << AxisBits) - 1L;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 WorldToVoxel(float3 worldPos, float3 origin, float invVoxelSize) => (int3)math.floor((worldPos - origin) * invVoxelSize);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float3 VoxelCenterToWorld(int3 voxelCoord, float3 origin, float voxelSize) => origin + ((float3)voxelCoord + new float3(0.5f)) * voxelSize;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 VoxelToChunk(int3 voxelCoord) => new(voxelCoord.x >> ChunkShift, voxelCoord.y >> ChunkShift, voxelCoord.z >> ChunkShift);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 VoxelToLocal(int3 voxelCoord) => new(voxelCoord.x & ChunkMask, voxelCoord.y & ChunkMask, voxelCoord.z & ChunkMask);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 ChunkLocalToVoxel(int3 chunkCoord, int3 localCoord) => new((chunkCoord.x << ChunkShift) + localCoord.x, (chunkCoord.y << ChunkShift) + localCoord.y, (chunkCoord.z << ChunkShift) + localCoord.z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long PackKey(int3 coord)
        {
            var x = (long)(coord.x + AxisBias) & AxisMask;
            var y = (long)(coord.y + AxisBias) & AxisMask;
            var z = (long)(coord.z + AxisBias) & AxisMask;
            return x | (y << AxisBits) | (z << (AxisBits * 2));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 UnpackKey(long key)
        {
            var x = (int)(key & AxisMask) - AxisBias;
            var y = (int)((key >> AxisBits) & AxisMask) - AxisBias;
            var z = (int)((key >> (AxisBits * 2)) & AxisMask) - AxisBias;
            return new int3(x, y, z);
        }
    }
}
