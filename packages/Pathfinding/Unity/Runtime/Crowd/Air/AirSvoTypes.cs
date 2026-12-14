using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Crowd.Air
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct AirSvoChunkData
    {
        public uint Octant8Mask;
        public uint Sub4Mask0;
        public uint Sub4Mask1;
        public uint Sub4Mask2;
        public uint Sub4Mask3;
        public int Level1MaskOffset;
        public byte ChunkCodeAndMinClearance;
        public byte AreaFlagAndMaxClearance;
        public ushort Pad;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly int GetOctant8Code(int oct) => (int)((Octant8Mask >> (oct * 2)) & 3u);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly int GetSub4Code(int sb)
        {
            var word = sb >> 4;
            var shift = (sb & 15) * 2;
            var bits = word == 0 ? Sub4Mask0 : (word == 1 ? Sub4Mask1 : (word == 2 ? Sub4Mask2 : Sub4Mask3));
            return (int)((bits >> shift) & 3u);
        }
    }

    // 24-byte cache-resident open-addressing hash slot (2048 slots = 48 KiB per worker)
    [StructLayout(LayoutKind.Sequential)]
    internal struct AirHashSlot
    {
        public long Key;
        public float G;
        public short ParentSlot;
        public ushort Stamp;
        public short EntryX4;
        public short EntryY4;
        public short EntryZ4;
        public byte SizeLog2;
        public byte Closed;
    }

    // 8-byte binary min-heap entry (2048 slots = 16 KiB per worker -> 48 + 16 = 64 KiB <= 192 KiB scratch slot)
    [StructLayout(LayoutKind.Sequential)]
    internal struct AirHeapSlot
    {
        public int TableSlot;
        public float F;
    }

    internal struct AirPathQuery
    {
        public int3 StartVoxel;
        public int3 GoalVoxel;
        public byte ReqClearance;
        public int ScratchSlotIndex;
    }

    internal struct AirPathResult
    {
        public FixedList512Bytes<float3> Waypoints;
        public int ExpandedNodes;
        public byte Found;
        public byte IsPartial;
    }

    internal struct AirConfinementEscapeRequest
    {
        public int AgentIndex;
        public int3 StartVoxel;
        public byte ReqClearance;
    }

    internal struct AirConfinementEscapeResult
    {
        public int AgentIndex;
        public int3 EscapeVoxel;
        public byte Escaped;
        public byte UsedStage;
    }

    internal readonly struct AirSectorKey : IEquatable<AirSectorKey>
    {
        public readonly int3 SectorCoord;
        public readonly int GoalSlot;
        public readonly byte ReqClearance;

        public AirSectorKey(int3 sectorCoord, int goalSlot, byte reqClearance)
        {
            SectorCoord = sectorCoord;
            GoalSlot = goalSlot;
            ReqClearance = reqClearance;
        }

        public bool Equals(AirSectorKey other) =>
            math.all(SectorCoord == other.SectorCoord)
            && GoalSlot == other.GoalSlot
            && ReqClearance == other.ReqClearance;

        public override bool Equals(object? obj) => obj is AirSectorKey other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(SectorCoord.x, SectorCoord.y, SectorCoord.z, GoalSlot, ReqClearance);
    }

    internal struct AirAgentPathState
    {
        public int3 CurrentSector;
        public byte HasSector;
        public int WaypointIndex;
        public float ReplanCooldown;
        public byte PartialStallCount;
        public float LastProgressDistSq;
        public float3 LastPlannedGoalPos;
        public uint LastWorldVersion;
    }

    internal static class AirSvoMath
    {
        public const int ScratchHashSize = 2048;
        public const int ScratchHashMask = ScratchHashSize - 1;
        public const int ScratchHeapCapacity = 2048;
        public const int HashByteOffset = 0;
        public const int HeapByteOffset = ScratchHashSize * 24;
        public const int RevVoxelsByteOffset = HeapByteOffset + ScratchHeapCapacity * 8;
        public const int MaxTraceVoxels = 4096;
        public const int MaxParallelQueriesPerBatch = 14;
        public const int FirstAirScratchSlot = 2;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float CoarsePriorityMeters(int w) =>
            w >= 16 ? 4.0f : (w >= 8 ? 2.5f : (w >= 4 ? 1.2f : (w >= 2 ? 0.4f : 0f)));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte SizeToLog2(int w) =>
            w >= 16 ? (byte)4 : (w >= 8 ? (byte)3 : (w >= 4 ? (byte)2 : (w >= 2 ? (byte)1 : (byte)0)));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int4 UnpackNodeFromKey(long key, byte sizeLog2)
        {
            var v = VoxelGridCoord.UnpackKeyNav(key);
            return new int4(v.X, v.Y, v.Z, 1 << sizeLog2);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float3 UnpackEntryPos(in AirHashSlot slot) =>
            new(slot.EntryX4 * 0.25f, slot.EntryY4 * 0.25f, slot.EntryZ4 * 0.25f);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static AirHashSlot PackHashSlot(
            long key,
            int4 node,
            float3 entryPos,
            float g,
            int parentSlot,
            ushort stamp
        ) =>
            new()
            {
                Key = key,
                G = g,
                ParentSlot = (short)parentSlot,
                Stamp = stamp,
                EntryX4 = (short)math.round(entryPos.x * 4f),
                EntryY4 = (short)math.round(entryPos.y * 4f),
                EntryZ4 = (short)math.round(entryPos.z * 4f),
                SizeLog2 = SizeToLog2(node.w),
                Closed = 0,
            };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float3 ComputePortalEntryPos(int4 cur, float3 curPos, int4 nb, int3 dir, float3 goalPos)
        {
            var ovMin = new float3(
                math.max(cur.x, nb.x) + 0.5f,
                math.max(cur.y, nb.y) + 0.5f,
                math.max(cur.z, nb.z) + 0.5f
            );
            var ovMax = new float3(
                math.min(cur.x + cur.w, nb.x + nb.w) - 0.5f,
                math.min(cur.y + cur.w, nb.y + nb.w) - 0.5f,
                math.min(cur.z + cur.w, nb.z + nb.w) - 0.5f
            );

            var faceX = dir.x > 0 ? nb.x + 0.5f : (dir.x < 0 ? nb.x + nb.w - 0.5f : 0f);
            var faceY = dir.y > 0 ? nb.y + 0.5f : (dir.y < 0 ? nb.y + nb.w - 0.5f : 0f);
            var faceZ = dir.z > 0 ? nb.z + 0.5f : (dir.z < 0 ? nb.z + nb.w - 0.5f : 0f);

            var ray = goalPos - curPos;
            var t = -1f;
            if (dir.x != 0 && math.abs(ray.x) > 1e-4f)
            {
                t = (faceX - curPos.x) / ray.x;
            }
            else if (dir.y != 0 && math.abs(ray.y) > 1e-4f)
            {
                t = (faceY - curPos.y) / ray.y;
            }
            else if (dir.z != 0 && math.abs(ray.z) > 1e-4f)
            {
                t = (faceZ - curPos.z) / ray.z;
            }

            var target = (t > 0f && t < 1f) ? (curPos + ray * t) : goalPos;
            var x = dir.x != 0 ? faceX : math.clamp(target.x, ovMin.x, ovMax.x);
            var y = dir.y != 0 ? faceY : math.clamp(target.y, ovMin.y, ovMax.y);
            var z = dir.z != 0 ? faceZ : math.clamp(target.z, ovMin.z, ovMax.z);
            return new float3(x, y, z);
        }
    }
}
