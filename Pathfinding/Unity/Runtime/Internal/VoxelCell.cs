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
        public static VoxelCell Pack(VoxelOccupancy occupancy, byte surfaceMask, byte quantizedNormal, byte clearance, byte areaId, byte flags)
        {
            var raw = ((uint)occupancy & 0x3u) | (((uint)surfaceMask & 0x3Fu) << SurfaceShift) | (((uint)quantizedNormal & 0xFFu) << NormalShift) | (((uint)clearance & 0x3Fu) << ClearanceShift) | (((uint)areaId & 0xFFu) << AreaShift) | (((uint)flags & 0x3u) << FlagsShift);
            return new VoxelCell(raw);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public VoxelCell WithDerived(byte surfaceMask, byte quantizedNormal, byte clearance)
        {
            var cleared = Raw & ~(SurfaceBitsMask | NormalBitsMask | ClearanceBitsMask);
            var updated = cleared | (((uint)surfaceMask & 0x3Fu) << SurfaceShift) | (((uint)quantizedNormal & 0xFFu) << NormalShift) | (((uint)clearance & 0x3Fu) << ClearanceShift);
            return new VoxelCell(updated);
        }

        public bool Equals(VoxelCell other) => Raw == other.Raw;

        public override bool Equals(object obj) => obj is VoxelCell other && Raw == other.Raw;

        public override int GetHashCode() => (int)Raw;

        public static bool operator ==(VoxelCell left, VoxelCell right) => left.Raw == right.Raw;

        public static bool operator !=(VoxelCell left, VoxelCell right) => left.Raw != right.Raw;
    }
}
