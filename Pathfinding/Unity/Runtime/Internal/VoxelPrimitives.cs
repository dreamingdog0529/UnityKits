using System;
using System.Runtime.CompilerServices;

namespace UnityKits.Pathfinding.Internal
{
    internal enum VoxelOccupancy : byte
    {
        Empty = 0,
        SolidStatic = 1,
        SolidDynamic = 2,
        Reserved = 3,
    }

    internal readonly struct VoxelCell : IEquatable<VoxelCell>
    {
        public const byte SurfacePosX = 1 << 0;
        public const byte SurfaceNegX = 1 << 1;
        public const byte SurfacePosY = 1 << 2;
        public const byte SurfaceNegY = 1 << 3;
        public const byte SurfacePosZ = 1 << 4;
        public const byte SurfaceNegZ = 1 << 5;
        public const byte MaxClearance = 63;

        private const uint OccupancyMask = 0x3u;
        private const int SurfaceShift = 2;
        private const uint SurfaceBitsMask = 0x3Fu << SurfaceShift;
        private const int NormalShift = 8;
        private const uint NormalBitsMask = 0xFFu << NormalShift;
        private const int ClearanceShift = 16;
        private const uint ClearanceBitsMask = 0x3Fu << ClearanceShift;
        private const int AreaShift = 22;
        private const uint AreaBitsMask = 0xFFu << AreaShift;
        private const int FlagsShift = 30;
        private const uint FlagsBitsMask = 0x3u << FlagsShift;

        public readonly uint Raw;

        public static VoxelCell EmptyAir => Pack(VoxelOccupancy.Empty, 0, 0, MaxClearance, 0, 0);

        public static VoxelCell SolidStaticCell => Pack(VoxelOccupancy.SolidStatic, 0, 0, 0, 0, 0);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public VoxelCell(uint raw) => Raw = raw;

        public VoxelOccupancy Occupancy
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (VoxelOccupancy)(Raw & OccupancyMask);
        }

        public bool IsEmpty
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (Raw & OccupancyMask) == 0u;
        }

        public bool IsSolid
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (Raw & OccupancyMask) != 0u;
        }

        public byte SurfaceMask
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (byte)((Raw & SurfaceBitsMask) >> SurfaceShift);
        }

        public byte QuantizedNormal
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (byte)((Raw & NormalBitsMask) >> NormalShift);
        }

        public byte Clearance
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (byte)((Raw & ClearanceBitsMask) >> ClearanceShift);
        }

        public byte AreaId
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (byte)((Raw & AreaBitsMask) >> AreaShift);
        }

        public byte Flags
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (byte)((Raw & FlagsBitsMask) >> FlagsShift);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static VoxelCell Pack(
            VoxelOccupancy occupancy,
            byte surfaceMask,
            byte quantizedNormal,
            byte clearance,
            byte areaId,
            byte flags
        )
        {
            var raw =
                ((uint)occupancy & 0x3u)
                | (((uint)surfaceMask & 0x3Fu) << SurfaceShift)
                | (((uint)quantizedNormal & 0xFFu) << NormalShift)
                | (((uint)clearance & 0x3Fu) << ClearanceShift)
                | (((uint)areaId & 0xFFu) << AreaShift)
                | (((uint)flags & 0x3u) << FlagsShift);
            return new VoxelCell(raw);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public VoxelCell WithDerived(byte surfaceMask, byte quantizedNormal, byte clearance)
        {
            var cleared = Raw & ~(SurfaceBitsMask | NormalBitsMask | ClearanceBitsMask);
            var updated =
                cleared
                | (((uint)surfaceMask & 0x3Fu) << SurfaceShift)
                | (((uint)quantizedNormal & 0xFFu) << NormalShift)
                | (((uint)clearance & 0x3Fu) << ClearanceShift);
            return new VoxelCell(updated);
        }

        public bool Equals(VoxelCell other) => Raw == other.Raw;

        public override bool Equals(object? obj) => obj is VoxelCell other && Raw == other.Raw;

        public override int GetHashCode() => (int)Raw;

        public static bool operator ==(VoxelCell left, VoxelCell right) => left.Raw == right.Raw;

        public static bool operator !=(VoxelCell left, VoxelCell right) => left.Raw != right.Raw;
    }

    internal static class Morton3D
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Encode(int x, int y, int z) =>
            (int)(Part1By2((uint)x & 0xFu) | (Part1By2((uint)y & 0xFu) << 1) | (Part1By2((uint)z & 0xFu) << 2));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Encode(NavInt3 local) => Encode(local.X, local.Y, local.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavInt3 DecodeNav(int code)
        {
            var c = (uint)code;
            return new NavInt3((int)Compact1By2(c), (int)Compact1By2(c >> 1), (int)Compact1By2(c >> 2));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Part1By2(uint n)
        {
            n &= 0xFu;
            n = (n | (n << 4)) & 0x000000C3u;
            n = (n | (n << 2)) & 0x00000249u;
            return n;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Compact1By2(uint n)
        {
            n &= 0x00000249u;
            n = (n | (n >> 2)) & 0x000000C3u;
            n = (n | (n >> 4)) & 0x0000000Fu;
            return n;
        }
    }

    internal static class NormalEncoding
    {
        private const uint GridSteps = 14u;
        private const uint GridWidth = 15u;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte Encode(NavVec3 normal)
        {
            var lenSq = normal.LengthSquared;
            if (lenSq < 1e-8f || !float.IsFinite(lenSq))
            {
                return 0;
            }

            var inv = 1f / MathF.Sqrt(lenSq);
            var nx = normal.X * inv;
            var ny = normal.Y * inv;
            var nz = normal.Z * inv;
            var sum = MathF.Abs(nx) + MathF.Abs(ny) + MathF.Abs(nz);
            var px = nx / sum;
            var py = ny / sum;
            if (nz < 0f)
            {
                var sx = px >= 0f ? 1f : -1f;
                var sy = py >= 0f ? 1f : -1f;
                var nextX = (1f - MathF.Abs(py)) * sx;
                var nextY = (1f - MathF.Abs(px)) * sy;
                px = nextX;
                py = nextY;
            }

            var qx = (uint)Math.Clamp((int)MathF.Round((px * 0.5f + 0.5f) * GridSteps), 0, (int)GridSteps);
            var qy = (uint)Math.Clamp((int)MathF.Round((py * 0.5f + 0.5f) * GridSteps), 0, (int)GridSteps);
            return (byte)(qy * GridWidth + qx + 1u);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 DecodeNav(byte encoded)
        {
            if (encoded == 0)
            {
                return NavVec3.Zero;
            }

            var index = (uint)(encoded - 1);
            var qx = Math.Min(index % GridWidth, GridSteps) / (float)GridSteps;
            var qy = Math.Min(index / GridWidth, GridSteps) / (float)GridSteps;
            var px = qx * 2f - 1f;
            var py = qy * 2f - 1f;
            var nx = px;
            var ny = py;
            var nz = 1f - MathF.Abs(px) - MathF.Abs(py);
            if (nz < 0f)
            {
                var sx = nx >= 0f ? 1f : -1f;
                var sy = ny >= 0f ? 1f : -1f;
                nx = (1f - MathF.Abs(py)) * sx;
                ny = (1f - MathF.Abs(px)) * sy;
            }

            return NavVec3.NormalizeSafe(new NavVec3(nx, ny, nz), NavVec3.Up);
        }
    }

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
        public static NavInt3 WorldToVoxel(NavVec3 worldPos, NavVec3 origin, float invVoxelSize) =>
            new(
                (int)MathF.Floor((worldPos.X - origin.X) * invVoxelSize),
                (int)MathF.Floor((worldPos.Y - origin.Y) * invVoxelSize),
                (int)MathF.Floor((worldPos.Z - origin.Z) * invVoxelSize)
            );

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavVec3 VoxelCenterToWorld(NavInt3 voxelCoord, NavVec3 origin, float voxelSize) =>
            new(
                origin.X + (voxelCoord.X + 0.5f) * voxelSize,
                origin.Y + (voxelCoord.Y + 0.5f) * voxelSize,
                origin.Z + (voxelCoord.Z + 0.5f) * voxelSize
            );

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavInt3 VoxelToChunk(NavInt3 voxelCoord) =>
            new(voxelCoord.X >> ChunkShift, voxelCoord.Y >> ChunkShift, voxelCoord.Z >> ChunkShift);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavInt3 VoxelToLocal(NavInt3 voxelCoord) =>
            new(voxelCoord.X & ChunkMask, voxelCoord.Y & ChunkMask, voxelCoord.Z & ChunkMask);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavInt3 ChunkLocalToVoxel(NavInt3 chunkCoord, NavInt3 localCoord) =>
            new(
                (chunkCoord.X << ChunkShift) + localCoord.X,
                (chunkCoord.Y << ChunkShift) + localCoord.Y,
                (chunkCoord.Z << ChunkShift) + localCoord.Z
            );

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long PackKey(int x, int y, int z)
        {
            var px = (long)(x + AxisBias) & AxisMask;
            var py = (long)(y + AxisBias) & AxisMask;
            var pz = (long)(z + AxisBias) & AxisMask;
            return px | (py << AxisBits) | (pz << (AxisBits * 2));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long PackKey(NavInt3 coord) => PackKey(coord.X, coord.Y, coord.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static NavInt3 UnpackKeyNav(long key)
        {
            var x = (int)(key & AxisMask) - AxisBias;
            var y = (int)((key >> AxisBits) & AxisMask) - AxisBias;
            var z = (int)((key >> (AxisBits * 2)) & AxisMask) - AxisBias;
            return new NavInt3(x, y, z);
        }
    }
}
