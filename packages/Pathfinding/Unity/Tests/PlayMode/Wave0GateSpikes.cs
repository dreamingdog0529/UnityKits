using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    internal static class Wave0GateSpikes
    {
        public const int ChunkSize = VoxelGridCoord.ChunkSize;
        public const int VoxelsPerChunk = VoxelGridCoord.VoxelsPerChunk;
        public const int GroundDialBuckets = 256;
        public const int MaxSurfaceEdges = 4;
        public const int AirMaxExpandedNodes = 2048;

        public const byte FacePosX = 0;
        public const byte FaceNegX = 1;
        public const byte FacePosY = 2;
        public const byte FaceNegY = 3;
        public const byte FacePosZ = 4;
        public const byte FaceNegZ = 5;

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        public struct SpikeSurfaceFaceNode
        {
            public ushort PackedLocalCoord;
            public byte FaceDir;
            public byte NonConnectedEdgeMask;
            public byte AreaId;
            public byte Flags;
            public ushort Pad;
            public ushort Neighbor0;
            public ushort Neighbor1;
            public ushort Neighbor2;
            public ushort Neighbor3;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SpikeSurfaceFlowSlot
        {
            public ushort Distance;
            public sbyte FlowU;
            public sbyte FlowV;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SpikeAirChunkSummary20B
        {
            public uint SubMask0;
            public uint SubMask1;
            public uint SubMask2;
            public uint SubMask3;
            public byte ChunkCodeAndMinClearance;
            public byte AreaFlagAndMaxClearance;
            public ushort VersionLow16;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public readonly int GetSubCode(int sb)
            {
                var word = sb >> 4;
                var shift = (sb & 15) * 2;
                var bits = word == 0 ? SubMask0 : (word == 1 ? SubMask1 : (word == 2 ? SubMask2 : SubMask3));
                return (int)((bits >> shift) & 3u);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SpikeSvoChunkData
        {
            // Level 3 (8x8x8): 8 octants x 2 bits = 16 bits, Level 2 (4x4x4): 64 x 2 bits = 128 bits,
            // Level 1 (2x2x2): 512 x 1 bit uniform-empty-safe = 64 bytes -> stored separately in SvoLevel1Masks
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

        public struct SpikeSpatialKey : IComparable<SpikeSpatialKey>
        {
            public ulong Hash;
            public int Index;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public int CompareTo(SpikeSpatialKey other)
            {
                var c = Hash.CompareTo(other.Hash);
                return c != 0 ? c : Index.CompareTo(other.Index);
            }
        }

        public struct SpikeSurfaceAgent
        {
            public float3 Position;
            public float3 Velocity;
            public float3 Normal;
            public float Radius;
            public float MaxSpeed;
            public int CurrentFace;
            public byte Active;
        }

        public struct SpikeAirQuery
        {
            public int3 Start;
            public int3 Goal;
            public byte ReqClearance;
        }

        public struct SpikeAirResult
        {
            public int ExpandedNodes;
            public float PathLength;
            public float RawPolylineLength;
            public int IllegalShortcuts;
            public byte Found;
            public byte ManagedFallback;
        }

        public const int AirScratchHashSize = 2048;
        public const int AirScratchHashMask = AirScratchHashSize - 1;
        public const int AirScratchHeapCapacity = 2048;

        internal struct AirHeapSlot
        {
            public int TableSlot;
            public float F;
        }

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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float CoarsePriorityMeters(int w) =>
            w >= 16 ? 4.0f : (w >= 8 ? 2.5f : (w >= 4 ? 1.2f : (w >= 2 ? 0.4f : 0f)));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static byte SizeToLog2(int w) =>
            w >= 16 ? (byte)4 : (w >= 8 ? (byte)3 : (w >= 4 ? (byte)2 : (w >= 2 ? (byte)1 : (byte)0)));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int4 UnpackNodeFromKey(long key, byte sizeLog2)
        {
            var v = VoxelGridCoord.UnpackKeyNav(key);
            return new int4(v.X, v.Y, v.Z, 1 << sizeLog2);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float3 UnpackEntryPos(in AirHashSlot slot) =>
            new float3(slot.EntryX4 * 0.25f, slot.EntryY4 * 0.25f, slot.EntryZ4 * 0.25f);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static AirHashSlot PackHashSlot(
            long key,
            int4 node,
            float3 entryPos,
            float g,
            int parentSlot,
            ushort stamp
        ) =>
            new AirHashSlot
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

        [BurstDiscard]
        private static void MarkNotBurstCompiled(ref byte isManagedFallback)
        {
            isManagedFallback = 1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void FlatHeapPush(
            ref NativeArray<AirHeapSlot> heap,
            int heapBase,
            ref int heapCount,
            AirHeapSlot entry
        )
        {
            if (heapCount >= AirScratchHeapCapacity)
            {
                return;
            }

            var idx = heapCount++;
            while (idx > 0)
            {
                var parent = (idx - 1) >> 1;
                var pItem = heap[heapBase + parent];
                if (pItem.F <= entry.F)
                {
                    break;
                }

                heap[heapBase + idx] = pItem;
                idx = parent;
            }

            heap[heapBase + idx] = entry;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static AirHeapSlot FlatHeapPop(ref NativeArray<AirHeapSlot> heap, int heapBase, ref int heapCount)
        {
            var root = heap[heapBase];
            var lastIdx = --heapCount;
            if (lastIdx > 0)
            {
                var last = heap[heapBase + lastIdx];
                var idx = 0;
                while (true)
                {
                    var left = (idx << 1) + 1;
                    if (left >= lastIdx)
                    {
                        break;
                    }

                    var right = left + 1;
                    var smallest = right < lastIdx && heap[heapBase + right].F < heap[heapBase + left].F ? right : left;
                    var sItem = heap[heapBase + smallest];
                    if (last.F <= sItem.F)
                    {
                        break;
                    }

                    heap[heapBase + idx] = sItem;
                    idx = smallest;
                }

                heap[heapBase + idx] = last;
            }

            return root;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int HashProbeSlot(
            ref NativeArray<AirHashSlot> table,
            int tableBase,
            ushort stamp,
            long key,
            out bool found
        )
        {
            // Fibonacci hash over 63-bit packed voxel key
            var h = (ulong)key * 11400714819323198485ul;
            var slot = (int)((h >> 53) & AirScratchHashMask);
            for (var probe = 0; probe < 64; probe++)
            {
                var idx = (slot + probe) & AirScratchHashMask;
                var entry = table[tableBase + idx];
                if (entry.Stamp != stamp)
                {
                    found = false;
                    return idx;
                }

                if (entry.Key == key)
                {
                    found = true;
                    return idx;
                }
            }

            found = false;
            return -1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float3 ComputePortalEntryPos(int4 cur, float3 curPos, int4 nb, int3 dir, float3 goalPos)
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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 FaceNormalInt(int faceDir) =>
            faceDir switch
            {
                FacePosX => new int3(1, 0, 0),
                FaceNegX => new int3(-1, 0, 0),
                FacePosY => new int3(0, 1, 0),
                FaceNegY => new int3(0, -1, 0),
                FacePosZ => new int3(0, 0, 1),
                _ => new int3(0, 0, -1),
            };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte FaceDirToSolidMask(int faceDir) =>
            faceDir switch
            {
                FacePosX => VoxelCell.SurfaceNegX,
                FaceNegX => VoxelCell.SurfacePosX,
                FacePosY => VoxelCell.SurfaceNegY,
                FaceNegY => VoxelCell.SurfacePosY,
                FacePosZ => VoxelCell.SurfaceNegZ,
                _ => VoxelCell.SurfacePosZ,
            };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void GetFaceTangents(int faceDir, out int3 t0, out int3 t1, out int3 t2, out int3 t3)
        {
            switch (faceDir)
            {
                case FacePosX:
                case FaceNegX:
                    t0 = new int3(0, 1, 0);
                    t1 = new int3(0, -1, 0);
                    t2 = new int3(0, 0, 1);
                    t3 = new int3(0, 0, -1);
                    break;
                case FacePosY:
                case FaceNegY:
                    t0 = new int3(1, 0, 0);
                    t1 = new int3(-1, 0, 0);
                    t2 = new int3(0, 0, 1);
                    t3 = new int3(0, 0, -1);
                    break;
                default:
                    t0 = new int3(1, 0, 0);
                    t1 = new int3(-1, 0, 0);
                    t2 = new int3(0, 1, 0);
                    t3 = new int3(0, -1, 0);
                    break;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int DirToFaceDir(int3 d)
        {
            if (d.x > 0)
            {
                return FacePosX;
            }

            if (d.x < 0)
            {
                return FaceNegX;
            }

            if (d.y > 0)
            {
                return FacePosY;
            }

            if (d.y < 0)
            {
                return FaceNegY;
            }

            return d.z > 0 ? FacePosZ : FaceNegZ;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long PackFaceKey(int3 airVoxel, int faceDir) =>
            (VoxelGridCoord.PackKey(airVoxel.x, airVoxel.y, airVoxel.z) << 3) | (uint)(faceDir & 7);

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        public struct SpikeOccupancyOverwriteJob : IJobParallelFor
        {
            [ReadOnly]
            public NativeArray<int> ChunkDynamicBases;

            public byte TargetOccupancy;

            [NativeDisableParallelForRestriction]
            public NativeArray<VoxelCell> DynamicVoxels;

            public void Execute(int chunkIdx)
            {
                var baseIdx = ChunkDynamicBases[chunkIdx] * VoxelsPerChunk;
                var occ = (VoxelOccupancy)TargetOccupancy;
                var replacement = occ == VoxelOccupancy.Empty ? VoxelCell.EmptyAir : VoxelCell.SolidStaticCell;
                for (var m = 0; m < VoxelsPerChunk; m++)
                {
                    var cur = DynamicVoxels[baseIdx + m];
                    if (cur.Occupancy != occ && (m & 3) == 0)
                    {
                        DynamicVoxels[baseIdx + m] = replacement;
                    }
                }
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        public struct SpikeHash2DJob : IJobParallelFor
        {
            [ReadOnly]
            public NativeArray<float3> Positions;

            public float InvCellSize;

            [WriteOnly]
            public NativeArray<SpikeSpatialKey> Keys;

            public void Execute(int index)
            {
                var p = Positions[index];
                var cx = (int)math.floor(p.x * InvCellSize) + (1 << 20);
                var cz = (int)math.floor(p.z * InvCellSize) + (1 << 20);
                Keys[index] = new SpikeSpatialKey { Hash = ((ulong)(uint)cx) | ((ulong)(uint)cz << 32), Index = index };
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        public struct SpikeHash3DJob : IJobParallelFor
        {
            [ReadOnly]
            public NativeArray<float3> Positions;

            public float InvCellSize;

            [WriteOnly]
            public NativeArray<SpikeSpatialKey> Keys;

            public void Execute(int index)
            {
                var cell = SpatialHashHelper.WorldToCell(Positions[index], InvCellSize);
                Keys[index] = new SpikeSpatialKey { Hash = SpatialHashHelper.PackCellKey(cell), Index = index };
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        public struct SpikeBuildRangesJob : IJob
        {
            [ReadOnly]
            public NativeArray<SpikeSpatialKey> SortedKeys;

            public NativeParallelHashMap<ulong, int2> Ranges;

            public void Execute()
            {
                Ranges.Clear();
                var n = SortedKeys.Length;
                var i = 0;
                while (i < n)
                {
                    var h = SortedKeys[i].Hash;
                    var start = i;
                    while (i < n && SortedKeys[i].Hash == h)
                    {
                        i++;
                    }

                    Ranges.TryAdd(h, new int2(start, i - start));
                }
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        public struct SpikeGroundTileDialJob : IJob
        {
            public int TileWidth;
            public int LayerCount;
            public int SeedIndex;

            [ReadOnly]
            public NativeArray<byte> Costs;

            [ReadOnly]
            public NativeArray<byte> Density;

            public NativeArray<ushort> Integration;
            public NativeArray<byte> FlowDirs;
            public NativeArray<int> BucketHeads;
            public NativeArray<int> NextInBucket;

            public void Execute()
            {
                var total = TileWidth * TileWidth * LayerCount;
                for (var i = 0; i < total; i++)
                {
                    Integration[i] = ushort.MaxValue;
                    FlowDirs[i] = 0;
                    NextInBucket[i] = -1;
                }

                for (var b = 0; b < GroundDialBuckets; b++)
                {
                    BucketHeads[b] = -1;
                }

                Integration[SeedIndex] = 0;
                BucketHeads[0] = SeedIndex;

                var remaining = 1;
                var currentDist = 0;
                var maxSteps = total * 4;
                var steps = 0;
                var layerSize = TileWidth * TileWidth;

                while (remaining > 0 && steps < maxSteps)
                {
                    var bIdx = currentDist & (GroundDialBuckets - 1);
                    var head = BucketHeads[bIdx];
                    if (head < 0)
                    {
                        currentDist++;
                        steps++;
                        continue;
                    }

                    BucketHeads[bIdx] = NextInBucket[head];
                    NextInBucket[head] = -1;
                    remaining--;

                    var dist = (int)Integration[head];
                    if (dist < currentDist)
                    {
                        continue;
                    }

                    var layer = head / layerSize;
                    var rem = head - layer * layerSize;
                    var z = rem / TileWidth;
                    var x = rem - z * TileWidth;

                    RelaxNeighbor(x + 1, z, layer, dist, 10, TileWidth, layerSize, ref remaining);
                    RelaxNeighbor(x - 1, z, layer, dist, 10, TileWidth, layerSize, ref remaining);
                    RelaxNeighbor(x, z + 1, layer, dist, 10, TileWidth, layerSize, ref remaining);
                    RelaxNeighbor(x, z - 1, layer, dist, 10, TileWidth, layerSize, ref remaining);
                    RelaxNeighbor(x + 1, z + 1, layer, dist, 14, TileWidth, layerSize, ref remaining);
                    RelaxNeighbor(x - 1, z + 1, layer, dist, 14, TileWidth, layerSize, ref remaining);
                    RelaxNeighbor(x + 1, z - 1, layer, dist, 14, TileWidth, layerSize, ref remaining);
                    RelaxNeighbor(x - 1, z - 1, layer, dist, 14, TileWidth, layerSize, ref remaining);
                }

                for (var i = 0; i < total; i++)
                {
                    var d0 = Integration[i];
                    if (d0 == ushort.MaxValue || d0 == 0)
                    {
                        FlowDirs[i] = 0;
                        continue;
                    }

                    var layer = i / layerSize;
                    var rem = i - layer * layerSize;
                    var z = rem / TileWidth;
                    var x = rem - z * TileWidth;
                    var best = d0;
                    byte bestDir = 0;

                    for (var dir = 0; dir < 8; dir++)
                    {
                        var dx = dir == 0 || dir == 4 || dir == 6 ? 1 : (dir == 1 || dir == 5 || dir == 7 ? -1 : 0);
                        var dz = dir == 2 || dir == 4 || dir == 5 ? 1 : (dir == 3 || dir == 6 || dir == 7 ? -1 : 0);
                        var nx = x + dx;
                        var nz = z + dz;
                        if (nx < 0 || nx >= TileWidth || nz < 0 || nz >= TileWidth)
                        {
                            continue;
                        }

                        var ni = layer * layerSize + nz * TileWidth + nx;
                        var nd = Integration[ni];
                        if (nd < best)
                        {
                            best = nd;
                            bestDir = (byte)(dir + 1);
                        }
                    }

                    FlowDirs[i] = bestDir;
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private void RelaxNeighbor(
                int nx,
                int nz,
                int layer,
                int baseDist,
                int moveWeight,
                int width,
                int layerSize,
                ref int remaining
            )
            {
                if (nx < 0 || nx >= width || nz < 0 || nz >= width)
                {
                    return;
                }

                var ni = layer * layerSize + nz * width + nx;
                var c = Costs[ni];
                if (c == 255)
                {
                    return;
                }

                var step = moveWeight + (c - 1) * 4 + (Density[ni] >> 1);
                var cand = baseDist + step;
                if (cand < Integration[ni] && cand < ushort.MaxValue)
                {
                    Integration[ni] = (ushort)cand;
                    var b = cand & (GroundDialBuckets - 1);
                    NextInBucket[ni] = BucketHeads[b];
                    BucketHeads[b] = ni;
                    remaining++;
                }
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        public struct SpikeBuildAir20BSummaryJob : IJobParallelFor
        {
            [ReadOnly]
            public VoxelVolumeReadOnly Volume;

            [ReadOnly]
            public NativeArray<int3> ChunkCoords;

            public NativeArray<SpikeAirChunkSummary20B> Summaries;

            public void Execute(int chunkIndex)
            {
                var coord = ChunkCoords[chunkIndex];
                if (
                    !Volume.ChunkMap.TryGetValue(coord, out var slot)
                    || slot.DynamicDataIndex == ChunkSlot.UniformAirIndex
                )
                {
                    Summaries[chunkIndex] = new SpikeAirChunkSummary20B
                    {
                        SubMask0 = 0u,
                        SubMask1 = 0u,
                        SubMask2 = 0u,
                        SubMask3 = 0u,
                        ChunkCodeAndMinClearance = (byte)(VoxelCell.MaxClearance << 2),
                        AreaFlagAndMaxClearance = (byte)(VoxelCell.MaxClearance << 1),
                        VersionLow16 = (ushort)(slot.Version & 0xFFFFu),
                    };
                    return;
                }

                if (slot.DynamicDataIndex == ChunkSlot.UniformSolidIndex)
                {
                    Summaries[chunkIndex] = new SpikeAirChunkSummary20B
                    {
                        SubMask0 = uint.MaxValue,
                        SubMask1 = uint.MaxValue,
                        SubMask2 = uint.MaxValue,
                        SubMask3 = uint.MaxValue,
                        ChunkCodeAndMinClearance = 3,
                        AreaFlagAndMaxClearance = 0,
                        VersionLow16 = (ushort)(slot.Version & 0xFFFFu),
                    };
                    return;
                }

                var dynBase = slot.DynamicDataIndex * VoxelsPerChunk;
                uint mask0 = 0u;
                uint mask1 = 0u;
                uint mask2 = 0u;
                uint mask3 = 0u;
                byte minClear = VoxelCell.MaxClearance;
                byte maxClear = 0;
                var hasNonDefaultArea = false;
                var chunkUniformArea = true;
                var chunkFirstAreaSet = false;
                byte chunkFirstArea = 0;
                var allSolid = true;
                var allEmptySafe = true;
                var allEmpty = true;

                for (var sb = 0; sb < 64; sb++)
                {
                    var bx = (sb & 3) << 2;
                    var by = ((sb >> 2) & 3) << 2;
                    var bz = ((sb >> 4) & 3) << 2;
                    var sbAllSolid = true;
                    var sbAllEmpty = true;
                    var sbAllClear2 = true;
                    var sbUniformArea = true;
                    var sbFirstAreaSet = false;
                    byte sbFirstArea = 0;

                    for (var dz = 0; dz < 4; dz++)
                    {
                        for (var dy = 0; dy < 4; dy++)
                        {
                            for (var dx = 0; dx < 4; dx++)
                            {
                                var m = VoxelMathUnity.EncodeMorton(new int3(bx + dx, by + dy, bz + dz));
                                var cell = Volume.DynamicVoxels[dynBase + m];
                                if (cell.IsSolid)
                                {
                                    sbAllEmpty = false;
                                    sbAllClear2 = false;
                                    allEmpty = false;
                                    allEmptySafe = false;
                                }
                                else
                                {
                                    sbAllSolid = false;
                                    allSolid = false;
                                    if (cell.Clearance < minClear)
                                    {
                                        minClear = cell.Clearance;
                                    }

                                    if (cell.Clearance > maxClear)
                                    {
                                        maxClear = cell.Clearance;
                                    }

                                    if (cell.AreaId != 0)
                                    {
                                        hasNonDefaultArea = true;
                                    }

                                    if (!sbFirstAreaSet)
                                    {
                                        sbFirstAreaSet = true;
                                        sbFirstArea = cell.AreaId;
                                    }
                                    else if (cell.AreaId != sbFirstArea)
                                    {
                                        sbUniformArea = false;
                                    }

                                    if (!chunkFirstAreaSet)
                                    {
                                        chunkFirstAreaSet = true;
                                        chunkFirstArea = cell.AreaId;
                                    }
                                    else if (cell.AreaId != chunkFirstArea)
                                    {
                                        chunkUniformArea = false;
                                    }

                                    if (cell.Clearance < 2)
                                    {
                                        sbAllClear2 = false;
                                        allEmptySafe = false;
                                    }
                                }
                            }
                        }
                    }

                    uint code = sbAllSolid ? 3u : (sbAllEmpty && sbUniformArea ? (sbAllClear2 ? 0u : 1u) : 2u);
                    var word = sb >> 4;
                    var shift = (sb & 15) * 2;
                    if (word == 0)
                    {
                        mask0 |= code << shift;
                    }
                    else if (word == 1)
                    {
                        mask1 |= code << shift;
                    }
                    else if (word == 2)
                    {
                        mask2 |= code << shift;
                    }
                    else
                    {
                        mask3 |= code << shift;
                    }
                }

                byte chunkCode = allSolid
                    ? (byte)3
                    : (allEmpty && chunkUniformArea ? (allEmptySafe ? (byte)0 : (byte)1) : (byte)2);
                if (allSolid)
                {
                    minClear = 0;
                }

                Summaries[chunkIndex] = new SpikeAirChunkSummary20B
                {
                    SubMask0 = mask0,
                    SubMask1 = mask1,
                    SubMask2 = mask2,
                    SubMask3 = mask3,
                    ChunkCodeAndMinClearance = (byte)((chunkCode & 3) | ((minClear & 0x3F) << 2)),
                    AreaFlagAndMaxClearance = (byte)((hasNonDefaultArea ? 1 : 0) | ((maxClear & 0x3F) << 1)),
                    VersionLow16 = (ushort)(slot.Version & 0xFFFFu),
                };
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        public struct SpikeBuildAirSvoJob : IJobParallelFor
        {
            [ReadOnly]
            public VoxelVolumeReadOnly Volume;

            [ReadOnly]
            public NativeArray<int3> ChunkCoords;

            public NativeArray<SpikeSvoChunkData> SvoChunks;

            [NativeDisableParallelForRestriction]
            public NativeArray<ulong> Level1Masks;

            public void Execute(int chunkIndex)
            {
                var coord = ChunkCoords[chunkIndex];
                // 16 ulongs per chunk: [0..7] = 2x2x2 uniform-area empty (clear>=1), [8..15] = clear>=2
                var l1Base = chunkIndex * 16;
                for (var w = 0; w < 16; w++)
                {
                    Level1Masks[l1Base + w] = 0ul;
                }

                if (
                    !Volume.ChunkMap.TryGetValue(coord, out var slot)
                    || slot.DynamicDataIndex == ChunkSlot.UniformAirIndex
                )
                {
                    SvoChunks[chunkIndex] = new SpikeSvoChunkData
                    {
                        Octant8Mask = 0u,
                        Sub4Mask0 = 0u,
                        Sub4Mask1 = 0u,
                        Sub4Mask2 = 0u,
                        Sub4Mask3 = 0u,
                        Level1MaskOffset = -1,
                        ChunkCodeAndMinClearance = (byte)(VoxelCell.MaxClearance << 2),
                        AreaFlagAndMaxClearance = (byte)(VoxelCell.MaxClearance << 1),
                    };
                    return;
                }

                if (slot.DynamicDataIndex == ChunkSlot.UniformSolidIndex)
                {
                    SvoChunks[chunkIndex] = new SpikeSvoChunkData
                    {
                        Octant8Mask = 0xFFFFu,
                        Sub4Mask0 = uint.MaxValue,
                        Sub4Mask1 = uint.MaxValue,
                        Sub4Mask2 = uint.MaxValue,
                        Sub4Mask3 = uint.MaxValue,
                        Level1MaskOffset = -1,
                        ChunkCodeAndMinClearance = 3,
                        AreaFlagAndMaxClearance = 0,
                    };
                    return;
                }

                var dynBase = slot.DynamicDataIndex * VoxelsPerChunk;
                uint sub4M0 = 0u;
                uint sub4M1 = 0u;
                uint sub4M2 = 0u;
                uint sub4M3 = 0u;
                byte minClear = VoxelCell.MaxClearance;
                byte maxClear = 0;
                var hasArea = false;
                var chunkUniformArea = true;
                var chunkFirstAreaSet = false;
                byte chunkFirstArea = 0;
                var allSolid = true;
                var allEmptySafe = true;
                var allEmpty = true;
                var subAreas = new FixedList128Bytes<byte>();
                for (var i = 0; i < 64; i++)
                {
                    subAreas.Add(0);
                }

                // Bottom-up: 2x2x2 blocks (512) -> 4x4x4 (64) -> 8x8x8 (8)
                for (var sb = 0; sb < 64; sb++)
                {
                    var bx = (sb & 3) << 2;
                    var by = ((sb >> 2) & 3) << 2;
                    var bz = ((sb >> 4) & 3) << 2;
                    var sbSolid = true;
                    var sbEmpty = true;
                    var sbClear2 = true;
                    var sbUniformArea = true;
                    var sbFirstAreaSet = false;
                    byte sbFirstArea = 0;

                    for (var oz = 0; oz < 2; oz++)
                    {
                        for (var oy = 0; oy < 2; oy++)
                        {
                            for (var ox = 0; ox < 2; ox++)
                            {
                                var b2Empty = true;
                                var b2Clear2 = true;
                                var b2UniformArea = true;
                                var b2FirstAreaSet = false;
                                byte b2FirstArea = 0;
                                var x0 = bx + ox * 2;
                                var y0 = by + oy * 2;
                                var z0 = bz + oz * 2;
                                for (var dz = 0; dz < 2; dz++)
                                {
                                    for (var dy = 0; dy < 2; dy++)
                                    {
                                        for (var dx = 0; dx < 2; dx++)
                                        {
                                            var m = VoxelMathUnity.EncodeMorton(new int3(x0 + dx, y0 + dy, z0 + dz));
                                            var c = Volume.DynamicVoxels[dynBase + m];
                                            if (c.IsSolid)
                                            {
                                                b2Empty = false;
                                                b2Clear2 = false;
                                                sbEmpty = false;
                                                sbClear2 = false;
                                                allEmpty = false;
                                                allEmptySafe = false;
                                            }
                                            else
                                            {
                                                sbSolid = false;
                                                allSolid = false;
                                                if (c.Clearance < minClear)
                                                {
                                                    minClear = c.Clearance;
                                                }

                                                if (c.Clearance > maxClear)
                                                {
                                                    maxClear = c.Clearance;
                                                }

                                                if (c.AreaId != 0)
                                                {
                                                    hasArea = true;
                                                }

                                                if (!b2FirstAreaSet)
                                                {
                                                    b2FirstAreaSet = true;
                                                    b2FirstArea = c.AreaId;
                                                }
                                                else if (c.AreaId != b2FirstArea)
                                                {
                                                    b2UniformArea = false;
                                                }

                                                if (!sbFirstAreaSet)
                                                {
                                                    sbFirstAreaSet = true;
                                                    sbFirstArea = c.AreaId;
                                                }
                                                else if (c.AreaId != sbFirstArea)
                                                {
                                                    sbUniformArea = false;
                                                }

                                                if (!chunkFirstAreaSet)
                                                {
                                                    chunkFirstAreaSet = true;
                                                    chunkFirstArea = c.AreaId;
                                                }
                                                else if (c.AreaId != chunkFirstArea)
                                                {
                                                    chunkUniformArea = false;
                                                }

                                                if (c.Clearance < 2)
                                                {
                                                    b2Clear2 = false;
                                                    sbClear2 = false;
                                                    allEmptySafe = false;
                                                }
                                            }
                                        }
                                    }
                                }

                                if (b2Empty && b2UniformArea)
                                {
                                    var l1Idx = ((x0 >> 1) & 7) | (((y0 >> 1) & 7) << 3) | (((z0 >> 1) & 7) << 6);
                                    var wordIdx = l1Idx >> 6;
                                    var bit = 1ul << (l1Idx & 63);
                                    Level1Masks[l1Base + wordIdx] |= bit;
                                    if (b2Clear2)
                                    {
                                        Level1Masks[l1Base + 8 + wordIdx] |= bit;
                                    }
                                }
                            }
                        }
                    }

                    subAreas[sb] = sbFirstArea;
                    uint code = sbSolid ? 3u : (sbEmpty && sbUniformArea ? (sbClear2 ? 0u : 1u) : 2u);
                    var word = sb >> 4;
                    var shift = (sb & 15) * 2;
                    if (word == 0)
                    {
                        sub4M0 |= code << shift;
                    }
                    else if (word == 1)
                    {
                        sub4M1 |= code << shift;
                    }
                    else if (word == 2)
                    {
                        sub4M2 |= code << shift;
                    }
                    else
                    {
                        sub4M3 |= code << shift;
                    }
                }

                uint oct8Mask = 0u;
                for (var oct = 0; oct < 8; oct++)
                {
                    var ox = (oct & 1) << 1;
                    var oy = ((oct >> 1) & 1) << 1;
                    var oz = ((oct >> 2) & 1) << 1;
                    var oSolid = true;
                    var oSafe = true;
                    var oEmpty = true;
                    var oUniformArea = true;
                    var oFirstSet = false;
                    byte oFirstArea = 0;
                    for (var dz = 0; dz < 2; dz++)
                    {
                        for (var dy = 0; dy < 2; dy++)
                        {
                            for (var dx = 0; dx < 2; dx++)
                            {
                                var sb = (ox + dx) | ((oy + dy) << 2) | ((oz + dz) << 4);
                                var word = sb >> 4;
                                var shift = (sb & 15) * 2;
                                var bits = word == 0 ? sub4M0 : (word == 1 ? sub4M1 : (word == 2 ? sub4M2 : sub4M3));
                                var c = (bits >> shift) & 3u;
                                if (c != 3u)
                                {
                                    oSolid = false;
                                }

                                if (c != 0u)
                                {
                                    oSafe = false;
                                }

                                if (c >= 2u)
                                {
                                    oEmpty = false;
                                }
                                else
                                {
                                    if (!oFirstSet)
                                    {
                                        oFirstSet = true;
                                        oFirstArea = subAreas[sb];
                                    }
                                    else if (subAreas[sb] != oFirstArea)
                                    {
                                        oUniformArea = false;
                                    }
                                }
                            }
                        }
                    }

                    uint oc = oSolid ? 3u : (oEmpty && oUniformArea ? (oSafe ? 0u : 1u) : 2u);
                    oct8Mask |= oc << (oct * 2);
                }

                byte chunkCode = allSolid
                    ? (byte)3
                    : (allEmpty && chunkUniformArea ? (allEmptySafe ? (byte)0 : (byte)1) : (byte)2);
                if (allSolid)
                {
                    minClear = 0;
                }

                SvoChunks[chunkIndex] = new SpikeSvoChunkData
                {
                    Octant8Mask = oct8Mask,
                    Sub4Mask0 = sub4M0,
                    Sub4Mask1 = sub4M1,
                    Sub4Mask2 = sub4M2,
                    Sub4Mask3 = sub4M3,
                    Level1MaskOffset = l1Base,
                    ChunkCodeAndMinClearance = (byte)((chunkCode & 3) | ((minClear & 0x3F) << 2)),
                    AreaFlagAndMaxClearance = (byte)((hasArea ? 1 : 0) | ((maxClear & 0x3F) << 1)),
                };
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        public struct SpikeAirPlanBAStarJob : IJobParallelFor
        {
            private const float HeuristicWeight = 1.40f;

            [ReadOnly]
            public VoxelVolumeReadOnly Volume;

            [ReadOnly]
            public NativeArray<SpikeAirChunkSummary20B> Summaries;

            [ReadOnly]
            public NativeArray<int> ChunkGrid;

            [ReadOnly]
            public NativeArray<int> ChunkDynBases;

            public int3 GridDims;

            [ReadOnly]
            public NativeArray<SpikeAirQuery> Queries;

            public AgentProfile Profile;
            public uint Stamp;
            public byte VerifyShortcuts;

            [NativeDisableParallelForRestriction]
            public NativeArray<AirHashSlot> ScratchHash;

            [NativeDisableParallelForRestriction]
            public NativeArray<AirHeapSlot> ScratchHeap;

            [WriteOnly]
            public NativeArray<SpikeAirResult> Results;

            public void Execute(int queryIndex)
            {
                byte isManaged = 0;
                MarkNotBurstCompiled(ref isManaged);

                var q = Queries[queryIndex];
                var profile = Profile;
                var reqClear = q.ReqClearance;
                var prefVoxels = (int)math.ceil(profile.PreferredWallClearance * Volume.InvVoxelSize);
                var startPos = (float3)q.Start + 0.5f;
                var goalPos = (float3)q.Goal + 0.5f;

                if (HasSafeUniformLos(q.Start, q.Goal, in profile, reqClear, prefVoxels))
                {
                    var directLen = math.length((float3)(q.Goal - q.Start)) * Volume.VoxelSize;
                    Results[queryIndex] = new SpikeAirResult
                    {
                        ExpandedNodes = 1,
                        PathLength = directLen,
                        RawPolylineLength = directLen * 1.15f,
                        IllegalShortcuts = 0,
                        Found = 1,
                        ManagedFallback = isManaged,
                    };
                    return;
                }

                var startNode = ResolveNode(q.Start, reqClear, out _);
                var goalNode = ResolveNode(q.Goal, reqClear, out _);
                if (startNode.w <= 0)
                {
                    Results[queryIndex] = new SpikeAirResult { ManagedFallback = isManaged };
                    return;
                }

                var tableBase = queryIndex * AirScratchHashSize;
                var heapBase = queryIndex * AirScratchHeapCapacity;
                var heapCount = 0;
                var stamp = (ushort)Stamp;

                var startKey = PackNodeKey(startNode);
                var startH = HeuristicPos(startPos, goalPos, in profile);
                var startSlot = HashProbeSlot(ref ScratchHash, tableBase, stamp, startKey, out _);
                ScratchHash[tableBase + startSlot] = PackHashSlot(startKey, startNode, startPos, 0f, -1, stamp);
                FlatHeapPush(
                    ref ScratchHeap,
                    heapBase,
                    ref heapCount,
                    new AirHeapSlot { TableSlot = startSlot, F = startH * HeuristicWeight }
                );

                var expanded = 0;
                var bestSlot = startSlot;
                var bestH = startH;
                var reached = false;

                while (heapCount > 0 && expanded < AirMaxExpandedNodes)
                {
                    var top = FlatHeapPop(ref ScratchHeap, heapBase, ref heapCount);
                    var curSlot = top.TableSlot;
                    var rec = ScratchHash[tableBase + curSlot];
                    if (rec.Closed != 0)
                    {
                        continue;
                    }

                    rec.Closed = 1;
                    ScratchHash[tableBase + curSlot] = rec;

                    var cur = UnpackNodeFromKey(rec.Key, rec.SizeLog2);
                    var curPos = UnpackEntryPos(in rec);
                    var curG = rec.G;

                    expanded++;
                    if (
                        NodeContainsVoxel(cur, q.Goal)
                        || cur.Equals(goalNode)
                        || (
                            cur.w >= 4
                            && (expanded & 7) == 0
                            && HasSafeUniformLos((int3)math.floor(curPos), q.Goal, in profile, reqClear, prefVoxels)
                        )
                    )
                    {
                        bestSlot = curSlot;
                        reached = true;
                        break;
                    }

                    var hCur = HeuristicPos(curPos, goalPos, in profile);
                    if (hCur < bestH)
                    {
                        bestH = hCur;
                        bestSlot = curSlot;
                    }

                    var curSize = cur.w;
                    for (var d = 0; d < 6; d++)
                    {
                        ExpandFaceNeighbors(
                            cur,
                            curSlot,
                            curPos,
                            curSize,
                            curG,
                            FaceNormalInt(d),
                            q.Goal,
                            goalPos,
                            reqClear,
                            tableBase,
                            heapBase,
                            stamp,
                            in profile,
                            ref heapCount
                        );
                    }
                }

                var rawCenterPoints = new FixedList4096Bytes<int3>();
                var portalPoints = new FixedList4096Bytes<int3>();
                if (reached)
                {
                    rawCenterPoints.Add(q.Goal);
                    portalPoints.Add(q.Goal);
                }

                var traceSlot = bestSlot;
                var guard = 0;
                while (traceSlot >= 0 && guard++ < 330 && rawCenterPoints.Length < 335)
                {
                    var rec = ScratchHash[tableBase + traceSlot];
                    rawCenterPoints.Add(NodeCenterVoxel(UnpackNodeFromKey(rec.Key, rec.SizeLog2)));
                    portalPoints.Add((int3)math.floor(UnpackEntryPos(in rec)));
                    traceSlot = rec.ParentSlot;
                }

                var rawLen = ComputePolylineLength(in rawCenterPoints);
                var illegal = 0;
                var smoothedLen = ComputeConditionalLosPathLength(in portalPoints, in profile, reqClear, ref illegal);
                Results[queryIndex] = new SpikeAirResult
                {
                    ExpandedNodes = expanded,
                    PathLength = smoothedLen,
                    RawPolylineLength = math.max(rawLen, smoothedLen),
                    IllegalShortcuts = illegal,
                    Found = (byte)(reached ? 1 : 0),
                    ManagedFallback = isManaged,
                };
            }

            private void ExpandFaceNeighbors(
                int4 cur,
                int curSlot,
                float3 curPos,
                int curSize,
                float curG,
                int3 dir,
                int3 goal,
                float3 goalPos,
                byte reqClear,
                int tableBase,
                int heapBase,
                ushort stamp,
                in AgentProfile profile,
                ref int heapCount
            )
            {
                var origin = new int3(cur.x, cur.y, cur.z);
                var clampedGoal = math.clamp(goal, origin, origin + new int3(curSize - 1));
                var faceCoord = dir.x > 0 ? origin.x + curSize : (dir.x < 0 ? origin.x - 1 : clampedGoal.x);
                var faceY = dir.y > 0 ? origin.y + curSize : (dir.y < 0 ? origin.y - 1 : clampedGoal.y);
                var faceZ = dir.z > 0 ? origin.z + curSize : (dir.z < 0 ? origin.z - 1 : clampedGoal.z);
                var primaryProbe = new int3(faceCoord, faceY, faceZ);

                var primaryNb = ResolveNode(primaryProbe, reqClear, out var primaryArea);
                if (math.abs(primaryNb.w) >= curSize)
                {
                    if (primaryNb.w > 0)
                    {
                        TryRelax(
                            cur,
                            curSlot,
                            curPos,
                            curG,
                            primaryNb,
                            primaryArea,
                            dir,
                            goalPos,
                            reqClear,
                            tableBase,
                            heapBase,
                            stamp,
                            in profile,
                            ref heapCount
                        );
                    }

                    return;
                }

                if (primaryNb.w > 0)
                {
                    TryRelax(
                        cur,
                        curSlot,
                        curPos,
                        curG,
                        primaryNb,
                        primaryArea,
                        dir,
                        goalPos,
                        reqClear,
                        tableBase,
                        heapBase,
                        stamp,
                        in profile,
                        ref heapCount
                    );
                }

                if (curSize <= 1)
                {
                    return;
                }

                var baseFace =
                    origin
                    + math.select(int3.zero, new int3(curSize), dir > 0)
                    + math.select(int3.zero, new int3(-1), dir < 0);
                GetFaceTangents(DirToFaceDir(dir), out var uAxis, out _, out var vAxis, out _);
                uAxis = math.abs(uAxis);
                vAxis = math.abs(vAxis);
                var half = curSize >> 1;

                for (var qv = 0; qv < 2; qv++)
                {
                    for (var qu = 0; qu < 2; qu++)
                    {
                        var quadOrigin = baseFace + uAxis * (qu * half) + vAxis * (qv * half);
                        var qProbe = quadOrigin + uAxis * (half >> 1) + vAxis * (half >> 1);
                        var qNb = ResolveNode(qProbe, reqClear, out var qArea);
                        if (math.abs(qNb.w) >= half)
                        {
                            if (qNb.w > 0 && !qNb.Equals(primaryNb))
                            {
                                TryRelax(
                                    cur,
                                    curSlot,
                                    curPos,
                                    curG,
                                    qNb,
                                    qArea,
                                    dir,
                                    goalPos,
                                    reqClear,
                                    tableBase,
                                    heapBase,
                                    stamp,
                                    in profile,
                                    ref heapCount
                                );
                            }

                            continue;
                        }

                        var subHalf = half >> 1;
                        if (subHalf == 0)
                        {
                            if (qNb.w > 0 && !qNb.Equals(primaryNb))
                            {
                                TryRelax(
                                    cur,
                                    curSlot,
                                    curPos,
                                    curG,
                                    qNb,
                                    qArea,
                                    dir,
                                    goalPos,
                                    reqClear,
                                    tableBase,
                                    heapBase,
                                    stamp,
                                    in profile,
                                    ref heapCount
                                );
                            }

                            continue;
                        }

                        for (var sv = 0; sv < 2; sv++)
                        {
                            for (var su = 0; su < 2; su++)
                            {
                                var sProbe =
                                    quadOrigin
                                    + uAxis * (su * subHalf + (subHalf >> 1))
                                    + vAxis * (sv * subHalf + (subHalf >> 1));
                                var sNb = ResolveNode(sProbe, reqClear, out var sArea);
                                if (sNb.w > 0 && !sNb.Equals(primaryNb))
                                {
                                    TryRelax(
                                        cur,
                                        curSlot,
                                        curPos,
                                        curG,
                                        sNb,
                                        sArea,
                                        dir,
                                        goalPos,
                                        reqClear,
                                        tableBase,
                                        heapBase,
                                        stamp,
                                        in profile,
                                        ref heapCount
                                    );
                                }
                            }
                        }
                    }
                }
            }

            private void TryRelax(
                int4 cur,
                int curSlot,
                float3 curPos,
                float curG,
                int4 neighbor,
                byte areaId,
                int3 dir,
                float3 goalPos,
                byte reqClear,
                int tableBase,
                int heapBase,
                ushort stamp,
                in AgentProfile profile,
                ref int heapCount
            )
            {
                var nextPos = ComputePortalEntryPos(cur, curPos, neighbor, dir, goalPos);
                if (!TryComputeAirStepCost(curPos, nextPos, neighbor, areaId, in profile, reqClear, out var stepCost))
                {
                    return;
                }

                var nextKey = PackNodeKey(neighbor);
                var tentativeG = curG + stepCost;
                var slot = HashProbeSlot(ref ScratchHash, tableBase, stamp, nextKey, out var found);
                if (slot < 0)
                {
                    return;
                }

                if (found && tentativeG >= ScratchHash[tableBase + slot].G - 1e-3f)
                {
                    return;
                }

                ScratchHash[tableBase + slot] = PackHashSlot(nextKey, neighbor, nextPos, tentativeG, curSlot, stamp);
                var h = HeuristicPos(nextPos, goalPos, in profile);
                var f = math.max(0f, tentativeG + h * HeuristicWeight - CoarsePriorityMeters(neighbor.w));
                FlatHeapPush(ref ScratchHeap, heapBase, ref heapCount, new AirHeapSlot { TableSlot = slot, F = f });
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private int LookupChunkIndex(int3 chunk)
            {
                var rel = chunk - Volume.MinChunk;
                return ChunkGrid[rel.x + rel.y * GridDims.x + rel.z * GridDims.x * GridDims.y];
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private VoxelCell FastGetCell(int3 voxel)
            {
                var chunk = VoxelMathUnity.VoxelToChunk(voxel);
                if (!Volume.IsChunkInBounds(chunk))
                {
                    return VoxelCell.SolidStaticCell;
                }

                var rel = chunk - Volume.MinChunk;
                var flat = rel.x + rel.y * GridDims.x + rel.z * GridDims.x * GridDims.y;
                var dynBase = ChunkDynBases[flat];
                if (dynBase == ChunkSlot.UniformAirIndex)
                {
                    return VoxelCell.EmptyAir;
                }

                if (dynBase == ChunkSlot.UniformSolidIndex)
                {
                    return VoxelCell.SolidStaticCell;
                }

                var local = VoxelMathUnity.VoxelToLocal(voxel);
                return Volume.DynamicVoxels[dynBase + VoxelMathUnity.EncodeMorton(local)];
            }

            private int4 ResolveNode(int3 voxel, byte reqClear, out byte areaId)
            {
                areaId = 0;
                var chunk = VoxelMathUnity.VoxelToChunk(voxel);
                if (!Volume.IsChunkInBounds(chunk))
                {
                    return new int4(0, 0, 0, -16);
                }

                var sumIdx = LookupChunkIndex(chunk);
                if (sumIdx < 0)
                {
                    var o = chunk * ChunkSize;
                    return new int4(o.x, o.y, o.z, 16);
                }

                var sum = Summaries[sumIdx];
                var chunkCode = sum.ChunkCodeAndMinClearance & 3;
                var chunkMinClear = (sum.ChunkCodeAndMinClearance >> 2) & 0x3F;
                var hasArea = (sum.AreaFlagAndMaxClearance & 1) != 0;
                if (chunkCode == 3)
                {
                    return new int4(0, 0, 0, -16);
                }

                if ((chunkCode == 0 || chunkCode == 1) && chunkMinClear >= reqClear)
                {
                    if (hasArea)
                    {
                        areaId = FastGetCell(voxel).AreaId;
                        if (!Profile.AllowsArea(areaId))
                        {
                            return new int4(0, 0, 0, -16);
                        }
                    }

                    var o = chunk * ChunkSize;
                    return new int4(o.x, o.y, o.z, 16);
                }

                var local = VoxelMathUnity.VoxelToLocal(voxel);
                var sb = (local.x >> 2) | ((local.y >> 2) << 2) | ((local.z >> 2) << 4);
                var sbCode = sum.GetSubCode(sb);
                if (sbCode == 3)
                {
                    return new int4(0, 0, 0, -4);
                }

                if ((sbCode == 0 && reqClear <= 2) || (sbCode == 1 && reqClear == 1))
                {
                    if (hasArea)
                    {
                        areaId = FastGetCell(voxel).AreaId;
                        if (!Profile.AllowsArea(areaId))
                        {
                            return new int4(0, 0, 0, -4);
                        }
                    }

                    var o = chunk * ChunkSize + new int3(local.x & ~3, local.y & ~3, local.z & ~3);
                    return new int4(o.x, o.y, o.z, 4);
                }

                var cell = FastGetCell(voxel);
                if (!cell.IsEmpty || cell.Clearance < reqClear || !Profile.AllowsArea(cell.AreaId))
                {
                    return int4.zero;
                }

                areaId = cell.AreaId;
                return new int4(voxel.x, voxel.y, voxel.z, 1);
            }

            private bool TryComputeAirStepCost(
                float3 fromPos,
                float3 toPos,
                int4 toNode,
                byte areaId,
                in AgentProfile profile,
                byte reqClear,
                out float cost
            )
            {
                var areaMult = profile.GetAreaCostMultiplier(areaId);
                var clearancePenalty = 1f;
                var prefVoxels = profile.PreferredWallClearance * Volume.InvVoxelSize;

                if (toNode.w == 1 && prefVoxels > 1f)
                {
                    var cell = FastGetCell(new int3(toNode.x, toNode.y, toNode.z));
                    if (cell.Clearance < reqClear)
                    {
                        cost = 0f;
                        return false;
                    }

                    if (cell.Clearance < prefVoxels)
                    {
                        var deficit = (prefVoxels - cell.Clearance) / math.max(1f, prefVoxels);
                        clearancePenalty = 1f + deficit * 0.5f;
                    }
                }

                var delta = toPos - fromPos;
                var dist = math.length(delta) * Volume.VoxelSize;
                var sizeBias = toNode.w >= 16 ? 0.94f : (toNode.w >= 4 ? 0.98f : 1.0f);
                cost = dist * areaMult * clearancePenalty * sizeBias;
                if (math.abs(delta.y) > 0.1f)
                {
                    var horiz = math.length(new float2(delta.x, delta.z));
                    var vertFrac = math.abs(delta.y) / math.max(1e-3f, math.abs(delta.y) + horiz);
                    cost *= 1f + (profile.VerticalCostMultiplier - 1f) * vertFrac;
                }

                return true;
            }

            private float ComputePolylineLength(in FixedList4096Bytes<int3> pts)
            {
                var len = 0f;
                for (var i = 1; i < pts.Length; i++)
                {
                    len += math.length((float3)(pts[i] - pts[i - 1])) * Volume.VoxelSize;
                }

                return len;
            }

            private float ComputeConditionalLosPathLength(
                in FixedList4096Bytes<int3> revPoints,
                in AgentProfile profile,
                byte reqClear,
                ref int illegalShortcuts
            )
            {
                if (revPoints.Length <= 1)
                {
                    return 0f;
                }

                var prefVoxels = (int)math.ceil(profile.PreferredWallClearance * Volume.InvVoxelSize);
                var totalLen = 0f;
                var anchor = revPoints.Length - 1;
                while (anchor > 0)
                {
                    var next = anchor - 1;
                    if (
                        anchor >= 2
                        && HasSafeUniformLos(revPoints[anchor], revPoints[0], in profile, reqClear, prefVoxels)
                    )
                    {
                        next = 0;
                    }
                    else
                    {
                        for (var cand = anchor - 2; cand >= 0; cand--)
                        {
                            if (HasSafeUniformLos(revPoints[anchor], revPoints[cand], in profile, reqClear, prefVoxels))
                            {
                                next = cand;
                            }
                            else
                            {
                                break;
                            }
                        }
                    }

                    var a = revPoints[anchor];
                    var b = revPoints[next];
                    if (
                        VerifyShortcuts != 0
                        && next < anchor - 1
                        && !VerifySegmentNoHazardViolation(a, b, in profile, reqClear)
                    )
                    {
                        illegalShortcuts++;
                    }

                    totalLen += math.length((float3)(b - a)) * Volume.VoxelSize;
                    anchor = next;
                }

                return totalLen;
            }

            private bool HasSafeUniformLos(int3 a, int3 b, in AgentProfile profile, byte reqClear, int prefVoxels)
            {
                var startCell = FastGetCell(a);
                var refArea = startCell.AreaId;
                var reqMin = (byte)math.max(reqClear, prefVoxels);
                var diff = b - a;
                var steps = math.max(math.abs(diff.x), math.max(math.abs(diff.y), math.abs(diff.z)));
                if (steps <= 1)
                {
                    return true;
                }

                var fa = (float3)a + 0.5f;
                var fb = (float3)b + 0.5f;
                var stepVec = (fb - fa) / steps;
                var s = 1;
                while (s <= steps)
                {
                    var p = fa + stepVec * s;
                    var v = (int3)math.floor(p);
                    var node = ResolveNode(v, reqMin, out var nodeArea);
                    if (node.w <= 0 || nodeArea != refArea || !profile.AllowsArea(nodeArea))
                    {
                        return false;
                    }

                    if (node.w > 1)
                    {
                        // Skip directly to the exit of this uniform safe box along the ray
                        var bMin = (float3)new int3(node.x, node.y, node.z);
                        var bMax = bMin + new float3(node.w);
                        var tx =
                            stepVec.x > 1e-5f
                                ? (bMax.x - p.x) / stepVec.x
                                : (stepVec.x < -1e-5f ? (bMin.x - p.x) / stepVec.x : 1e6f);
                        var ty =
                            stepVec.y > 1e-5f
                                ? (bMax.y - p.y) / stepVec.y
                                : (stepVec.y < -1e-5f ? (bMin.y - p.y) / stepVec.y : 1e6f);
                        var tz =
                            stepVec.z > 1e-5f
                                ? (bMax.z - p.z) / stepVec.z
                                : (stepVec.z < -1e-5f ? (bMin.z - p.z) / stepVec.z : 1e6f);
                        var tExit = math.min(tx, math.min(ty, tz));
                        s += math.max(1, (int)math.floor(tExit));
                    }
                    else
                    {
                        s++;
                    }
                }

                return true;
            }

            private bool VerifySegmentNoHazardViolation(int3 a, int3 b, in AgentProfile profile, byte reqClear)
            {
                var startMult = profile.GetAreaCostMultiplier(FastGetCell(a).AreaId);
                var diff = b - a;
                var steps = math.max(math.abs(diff.x), math.max(math.abs(diff.y), math.abs(diff.z)));
                if (steps <= 1)
                {
                    return true;
                }

                var fa = (float3)a + 0.5f;
                var fb = (float3)b + 0.5f;
                for (var s = 1; s < steps; s++)
                {
                    var v = (int3)math.floor(math.lerp(fa, fb, s / (float)steps));
                    var c = FastGetCell(v);
                    if (!c.IsEmpty || c.Clearance < reqClear)
                    {
                        return false;
                    }

                    if (profile.GetAreaCostMultiplier(c.AreaId) > startMult * 1.5f)
                    {
                        return false;
                    }
                }

                return true;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static int3 NodeCenterVoxel(int4 node) =>
                new int3(node.x + (node.w >> 1), node.y + (node.w >> 1), node.z + (node.w >> 1));

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static bool NodeContainsVoxel(int4 node, int3 v) =>
                v.x >= node.x
                && v.x < node.x + node.w
                && v.y >= node.y
                && v.y < node.y + node.w
                && v.z >= node.z
                && v.z < node.z + node.w;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private float HeuristicPos(float3 pos, float3 goalPos, in AgentProfile profile) =>
                math.length(pos - goalPos) * Volume.VoxelSize * profile.MinAreaCostMultiplier;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static long PackNodeKey(int4 node) => VoxelGridCoord.PackKey(node.x, node.y, node.z);
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        public struct SpikeAirPlanASvoAStarJob : IJobParallelFor
        {
            private const float HeuristicWeight = 1.40f;

            [ReadOnly]
            public VoxelVolumeReadOnly Volume;

            [ReadOnly]
            public NativeArray<SpikeSvoChunkData> SvoChunks;

            [ReadOnly]
            public NativeArray<ulong> Level1Masks;

            [ReadOnly]
            public NativeArray<int> ChunkGrid;

            [ReadOnly]
            public NativeArray<int> ChunkDynBases;

            public int3 GridDims;

            [ReadOnly]
            public NativeArray<SpikeAirQuery> Queries;

            public AgentProfile Profile;
            public uint Stamp;
            public byte VerifyShortcuts;

            [NativeDisableParallelForRestriction]
            public NativeArray<AirHashSlot> ScratchHash;

            [NativeDisableParallelForRestriction]
            public NativeArray<AirHeapSlot> ScratchHeap;

            [WriteOnly]
            public NativeArray<SpikeAirResult> Results;

            public void Execute(int queryIndex)
            {
                byte isManaged = 0;
                MarkNotBurstCompiled(ref isManaged);

                var q = Queries[queryIndex];
                var profile = Profile;
                var reqClear = q.ReqClearance;
                var prefVoxels = (int)math.ceil(profile.PreferredWallClearance * Volume.InvVoxelSize);
                var startPos = (float3)q.Start + 0.5f;
                var goalPos = (float3)q.Goal + 0.5f;

                if (HasUniformSafeLos(q.Start, q.Goal, in profile, reqClear, prefVoxels))
                {
                    var directLen = math.length((float3)(q.Goal - q.Start)) * Volume.VoxelSize;
                    Results[queryIndex] = new SpikeAirResult
                    {
                        ExpandedNodes = 1,
                        PathLength = directLen,
                        RawPolylineLength = directLen * 1.15f,
                        IllegalShortcuts = 0,
                        Found = 1,
                        ManagedFallback = isManaged,
                    };
                    return;
                }

                var startNode = ResolveSvoNode(q.Start, reqClear, out _);
                var goalNode = ResolveSvoNode(q.Goal, reqClear, out _);
                if (startNode.w <= 0)
                {
                    Results[queryIndex] = new SpikeAirResult { ManagedFallback = isManaged };
                    return;
                }

                var tableBase = queryIndex * AirScratchHashSize;
                var heapBase = queryIndex * AirScratchHeapCapacity;
                var heapCount = 0;
                var stamp = (ushort)Stamp;

                var startKey = PackSvoKey(startNode);
                var startH = HeuristicPos(startPos, goalPos, in profile);
                var startSlot = HashProbeSlot(ref ScratchHash, tableBase, stamp, startKey, out _);
                ScratchHash[tableBase + startSlot] = PackHashSlot(startKey, startNode, startPos, 0f, -1, stamp);
                FlatHeapPush(
                    ref ScratchHeap,
                    heapBase,
                    ref heapCount,
                    new AirHeapSlot { TableSlot = startSlot, F = startH * HeuristicWeight }
                );

                var expanded = 0;
                var bestSlot = startSlot;
                var bestH = startH;
                var reached = false;

                while (heapCount > 0 && expanded < AirMaxExpandedNodes)
                {
                    var top = FlatHeapPop(ref ScratchHeap, heapBase, ref heapCount);
                    var curSlot = top.TableSlot;
                    var rec = ScratchHash[tableBase + curSlot];
                    if (rec.Closed != 0)
                    {
                        continue;
                    }

                    rec.Closed = 1;
                    ScratchHash[tableBase + curSlot] = rec;

                    var cur = UnpackNodeFromKey(rec.Key, rec.SizeLog2);
                    var curPos = UnpackEntryPos(in rec);
                    var curG = rec.G;

                    expanded++;
                    if (
                        ContainsVoxel(cur, q.Goal)
                        || cur.Equals(goalNode)
                        || (
                            cur.w >= 4
                            && (expanded & 7) == 0
                            && HasUniformSafeLos((int3)math.floor(curPos), q.Goal, in profile, reqClear, prefVoxels)
                        )
                    )
                    {
                        bestSlot = curSlot;
                        reached = true;
                        break;
                    }

                    var hCur = HeuristicPos(curPos, goalPos, in profile);
                    if (hCur < bestH)
                    {
                        bestH = hCur;
                        bestSlot = curSlot;
                    }

                    var curSize = cur.w;
                    for (var d = 0; d < 6; d++)
                    {
                        ExpandSvoFace(
                            cur,
                            curSlot,
                            curPos,
                            curSize,
                            curG,
                            FaceNormalInt(d),
                            q.Goal,
                            goalPos,
                            reqClear,
                            tableBase,
                            heapBase,
                            stamp,
                            in profile,
                            ref heapCount
                        );
                    }
                }

                var rawCenterPoints = new FixedList4096Bytes<int3>();
                var portalPoints = new FixedList4096Bytes<int3>();
                if (reached)
                {
                    rawCenterPoints.Add(q.Goal);
                    portalPoints.Add(q.Goal);
                }

                var traceSlot = bestSlot;
                var guard = 0;
                while (traceSlot >= 0 && guard++ < 330 && rawCenterPoints.Length < 335)
                {
                    var rec = ScratchHash[tableBase + traceSlot];
                    rawCenterPoints.Add(NodeCenterVoxel(UnpackNodeFromKey(rec.Key, rec.SizeLog2)));
                    portalPoints.Add((int3)math.floor(UnpackEntryPos(in rec)));
                    traceSlot = rec.ParentSlot;
                }

                var rawLen = ComputePolylineLength(in rawCenterPoints);
                var illegal = 0;
                var smoothedLen = ComputeConditionalLos(in portalPoints, in profile, reqClear, ref illegal);
                Results[queryIndex] = new SpikeAirResult
                {
                    ExpandedNodes = expanded,
                    PathLength = smoothedLen,
                    RawPolylineLength = math.max(rawLen, smoothedLen),
                    IllegalShortcuts = illegal,
                    Found = (byte)(reached ? 1 : 0),
                    ManagedFallback = isManaged,
                };
            }

            private void ExpandSvoFace(
                int4 cur,
                int curSlot,
                float3 curPos,
                int curSize,
                float curG,
                int3 dir,
                int3 goal,
                float3 goalPos,
                byte reqClear,
                int tableBase,
                int heapBase,
                ushort stamp,
                in AgentProfile profile,
                ref int heapCount
            )
            {
                var origin = new int3(cur.x, cur.y, cur.z);
                var clampedGoal = math.clamp(goal, origin, origin + new int3(curSize - 1));
                var fx = dir.x > 0 ? origin.x + curSize : (dir.x < 0 ? origin.x - 1 : clampedGoal.x);
                var fy = dir.y > 0 ? origin.y + curSize : (dir.y < 0 ? origin.y - 1 : clampedGoal.y);
                var fz = dir.z > 0 ? origin.z + curSize : (dir.z < 0 ? origin.z - 1 : clampedGoal.z);
                var primaryProbe = new int3(fx, fy, fz);

                var primaryNb = ResolveSvoNode(primaryProbe, reqClear, out var primaryArea);
                if (math.abs(primaryNb.w) >= curSize)
                {
                    if (primaryNb.w > 0)
                    {
                        TryRelaxSvo(
                            cur,
                            curSlot,
                            curPos,
                            curG,
                            primaryNb,
                            primaryArea,
                            dir,
                            goalPos,
                            reqClear,
                            tableBase,
                            heapBase,
                            stamp,
                            in profile,
                            ref heapCount
                        );
                    }

                    return;
                }

                if (primaryNb.w > 0)
                {
                    TryRelaxSvo(
                        cur,
                        curSlot,
                        curPos,
                        curG,
                        primaryNb,
                        primaryArea,
                        dir,
                        goalPos,
                        reqClear,
                        tableBase,
                        heapBase,
                        stamp,
                        in profile,
                        ref heapCount
                    );
                }

                if (curSize <= 1)
                {
                    return;
                }

                var baseFace =
                    origin
                    + math.select(int3.zero, new int3(curSize), dir > 0)
                    + math.select(int3.zero, new int3(-1), dir < 0);
                GetFaceTangents(DirToFaceDir(dir), out var uAxis, out _, out var vAxis, out _);
                uAxis = math.abs(uAxis);
                vAxis = math.abs(vAxis);
                var half = curSize >> 1;

                for (var qv = 0; qv < 2; qv++)
                {
                    for (var qu = 0; qu < 2; qu++)
                    {
                        var quadOrigin = baseFace + uAxis * (qu * half) + vAxis * (qv * half);
                        var qProbe = quadOrigin + uAxis * (half >> 1) + vAxis * (half >> 1);
                        var qNb = ResolveSvoNode(qProbe, reqClear, out var qArea);
                        if (math.abs(qNb.w) >= half)
                        {
                            if (qNb.w > 0 && !qNb.Equals(primaryNb))
                            {
                                TryRelaxSvo(
                                    cur,
                                    curSlot,
                                    curPos,
                                    curG,
                                    qNb,
                                    qArea,
                                    dir,
                                    goalPos,
                                    reqClear,
                                    tableBase,
                                    heapBase,
                                    stamp,
                                    in profile,
                                    ref heapCount
                                );
                            }

                            continue;
                        }

                        var subHalf = half >> 1;
                        if (subHalf == 0)
                        {
                            if (qNb.w > 0 && !qNb.Equals(primaryNb))
                            {
                                TryRelaxSvo(
                                    cur,
                                    curSlot,
                                    curPos,
                                    curG,
                                    qNb,
                                    qArea,
                                    dir,
                                    goalPos,
                                    reqClear,
                                    tableBase,
                                    heapBase,
                                    stamp,
                                    in profile,
                                    ref heapCount
                                );
                            }

                            continue;
                        }

                        for (var sv = 0; sv < 2; sv++)
                        {
                            for (var su = 0; su < 2; su++)
                            {
                                var sProbe =
                                    quadOrigin
                                    + uAxis * (su * subHalf + (subHalf >> 1))
                                    + vAxis * (sv * subHalf + (subHalf >> 1));
                                var sNb = ResolveSvoNode(sProbe, reqClear, out var sArea);
                                if (sNb.w > 0 && !sNb.Equals(primaryNb))
                                {
                                    TryRelaxSvo(
                                        cur,
                                        curSlot,
                                        curPos,
                                        curG,
                                        sNb,
                                        sArea,
                                        dir,
                                        goalPos,
                                        reqClear,
                                        tableBase,
                                        heapBase,
                                        stamp,
                                        in profile,
                                        ref heapCount
                                    );
                                }
                            }
                        }
                    }
                }
            }

            private void TryRelaxSvo(
                int4 cur,
                int curSlot,
                float3 curPos,
                float curG,
                int4 neighbor,
                byte areaId,
                int3 dir,
                float3 goalPos,
                byte reqClear,
                int tableBase,
                int heapBase,
                ushort stamp,
                in AgentProfile profile,
                ref int heapCount
            )
            {
                var nextPos = ComputePortalEntryPos(cur, curPos, neighbor, dir, goalPos);
                var areaMult = profile.GetAreaCostMultiplier(areaId);
                var clearancePenalty = 1f;
                var prefVoxels = profile.PreferredWallClearance * Volume.InvVoxelSize;

                if (neighbor.w == 1 && prefVoxels > 1f)
                {
                    var cell = FastGetCell(new int3(neighbor.x, neighbor.y, neighbor.z));
                    if (cell.Clearance < reqClear)
                    {
                        return;
                    }

                    if (cell.Clearance < prefVoxels)
                    {
                        var deficit = (prefVoxels - cell.Clearance) / math.max(1f, prefVoxels);
                        clearancePenalty = 1f + deficit * 0.5f;
                    }
                }

                var delta = nextPos - curPos;
                var dist = math.length(delta) * Volume.VoxelSize;
                var sizeBias =
                    neighbor.w >= 16
                        ? 0.94f
                        : (neighbor.w >= 8 ? 0.96f : (neighbor.w >= 4 ? 0.98f : (neighbor.w >= 2 ? 0.99f : 1.0f)));
                var stepCost = dist * areaMult * clearancePenalty * sizeBias;
                if (math.abs(delta.y) > 0.1f)
                {
                    var horiz = math.length(new float2(delta.x, delta.z));
                    var vertFrac = math.abs(delta.y) / math.max(1e-3f, math.abs(delta.y) + horiz);
                    stepCost *= 1f + (profile.VerticalCostMultiplier - 1f) * vertFrac;
                }

                var nextKey = PackSvoKey(neighbor);
                var tentativeG = curG + stepCost;
                var slot = HashProbeSlot(ref ScratchHash, tableBase, stamp, nextKey, out var found);
                if (slot < 0)
                {
                    return;
                }

                if (found && tentativeG >= ScratchHash[tableBase + slot].G - 1e-3f)
                {
                    return;
                }

                ScratchHash[tableBase + slot] = PackHashSlot(nextKey, neighbor, nextPos, tentativeG, curSlot, stamp);
                var h = HeuristicPos(nextPos, goalPos, in profile);
                var f = math.max(0f, tentativeG + h * HeuristicWeight - CoarsePriorityMeters(neighbor.w));
                FlatHeapPush(ref ScratchHeap, heapBase, ref heapCount, new AirHeapSlot { TableSlot = slot, F = f });
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private int LookupChunkIndex(int3 chunk)
            {
                var rel = chunk - Volume.MinChunk;
                return ChunkGrid[rel.x + rel.y * GridDims.x + rel.z * GridDims.x * GridDims.y];
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private VoxelCell FastGetCell(int3 voxel)
            {
                var chunk = VoxelMathUnity.VoxelToChunk(voxel);
                if (!Volume.IsChunkInBounds(chunk))
                {
                    return VoxelCell.SolidStaticCell;
                }

                var rel = chunk - Volume.MinChunk;
                var flat = rel.x + rel.y * GridDims.x + rel.z * GridDims.x * GridDims.y;
                var dynBase = ChunkDynBases[flat];
                if (dynBase == ChunkSlot.UniformAirIndex)
                {
                    return VoxelCell.EmptyAir;
                }

                if (dynBase == ChunkSlot.UniformSolidIndex)
                {
                    return VoxelCell.SolidStaticCell;
                }

                var local = VoxelMathUnity.VoxelToLocal(voxel);
                return Volume.DynamicVoxels[dynBase + VoxelMathUnity.EncodeMorton(local)];
            }

            private int4 ResolveSvoNode(int3 voxel, byte reqClear, out byte areaId)
            {
                areaId = 0;
                var chunk = VoxelMathUnity.VoxelToChunk(voxel);
                if (!Volume.IsChunkInBounds(chunk))
                {
                    return new int4(0, 0, 0, -16);
                }

                var svoIdx = LookupChunkIndex(chunk);
                if (svoIdx < 0)
                {
                    var o = chunk * ChunkSize;
                    return new int4(o.x, o.y, o.z, 16);
                }

                var svo = SvoChunks[svoIdx];
                var chunkCode = svo.ChunkCodeAndMinClearance & 3;
                var chunkMinClear = (svo.ChunkCodeAndMinClearance >> 2) & 0x3F;
                var hasArea = (svo.AreaFlagAndMaxClearance & 1) != 0;
                if (chunkCode == 3)
                {
                    return new int4(0, 0, 0, -16);
                }

                if ((chunkCode == 0 || chunkCode == 1) && chunkMinClear >= reqClear)
                {
                    if (hasArea)
                    {
                        areaId = FastGetCell(voxel).AreaId;
                        if (!Profile.AllowsArea(areaId))
                        {
                            return new int4(0, 0, 0, -16);
                        }
                    }

                    var o = chunk * ChunkSize;
                    return new int4(o.x, o.y, o.z, 16);
                }

                var local = VoxelMathUnity.VoxelToLocal(voxel);
                var oct = (local.x >> 3) | ((local.y >> 3) << 1) | ((local.z >> 3) << 2);
                var octCode = svo.GetOctant8Code(oct);
                if (octCode == 3)
                {
                    return new int4(0, 0, 0, -8);
                }

                if ((octCode == 0 && reqClear <= 2) || (octCode == 1 && reqClear == 1))
                {
                    if (hasArea)
                    {
                        areaId = FastGetCell(voxel).AreaId;
                        if (!Profile.AllowsArea(areaId))
                        {
                            return new int4(0, 0, 0, -8);
                        }
                    }

                    var o = chunk * ChunkSize + new int3(local.x & ~7, local.y & ~7, local.z & ~7);
                    return new int4(o.x, o.y, o.z, 8);
                }

                var sb = (local.x >> 2) | ((local.y >> 2) << 2) | ((local.z >> 2) << 4);
                var sbCode = svo.GetSub4Code(sb);
                if (sbCode == 3)
                {
                    return new int4(0, 0, 0, -4);
                }

                if ((sbCode == 0 && reqClear <= 2) || (sbCode == 1 && reqClear == 1))
                {
                    if (hasArea)
                    {
                        areaId = FastGetCell(voxel).AreaId;
                        if (!Profile.AllowsArea(areaId))
                        {
                            return new int4(0, 0, 0, -4);
                        }
                    }

                    var o = chunk * ChunkSize + new int3(local.x & ~3, local.y & ~3, local.z & ~3);
                    return new int4(o.x, o.y, o.z, 4);
                }

                if (svo.Level1MaskOffset >= 0 && reqClear <= 2)
                {
                    var l1Idx = (local.x >> 1) | ((local.y >> 1) << 3) | ((local.z >> 1) << 6);
                    var maskWordBase = reqClear == 1 ? 0 : 8;
                    var word = Level1Masks[svo.Level1MaskOffset + maskWordBase + (l1Idx >> 6)];
                    if ((word & (1ul << (l1Idx & 63))) != 0ul)
                    {
                        if (hasArea)
                        {
                            areaId = FastGetCell(voxel).AreaId;
                            if (!Profile.AllowsArea(areaId))
                            {
                                return new int4(0, 0, 0, -2);
                            }
                        }

                        var o = chunk * ChunkSize + new int3(local.x & ~1, local.y & ~1, local.z & ~1);
                        return new int4(o.x, o.y, o.z, 2);
                    }
                }

                var cell = FastGetCell(voxel);
                if (!cell.IsEmpty || cell.Clearance < reqClear || !Profile.AllowsArea(cell.AreaId))
                {
                    return int4.zero;
                }

                areaId = cell.AreaId;
                return new int4(voxel.x, voxel.y, voxel.z, 1);
            }

            private float ComputePolylineLength(in FixedList4096Bytes<int3> pts)
            {
                var len = 0f;
                for (var i = 1; i < pts.Length; i++)
                {
                    len += math.length((float3)(pts[i] - pts[i - 1])) * Volume.VoxelSize;
                }

                return len;
            }

            private float ComputeConditionalLos(
                in FixedList4096Bytes<int3> revPoints,
                in AgentProfile profile,
                byte reqClear,
                ref int illegalShortcuts
            )
            {
                if (revPoints.Length <= 1)
                {
                    return 0f;
                }

                var prefVoxels = (int)math.ceil(profile.PreferredWallClearance * Volume.InvVoxelSize);
                var totalLen = 0f;
                var anchor = revPoints.Length - 1;
                while (anchor > 0)
                {
                    var next = anchor - 1;
                    if (
                        anchor >= 2
                        && HasUniformSafeLos(revPoints[anchor], revPoints[0], in profile, reqClear, prefVoxels)
                    )
                    {
                        next = 0;
                    }
                    else
                    {
                        for (var cand = anchor - 2; cand >= 0; cand--)
                        {
                            if (HasUniformSafeLos(revPoints[anchor], revPoints[cand], in profile, reqClear, prefVoxels))
                            {
                                next = cand;
                            }
                            else
                            {
                                break;
                            }
                        }
                    }

                    var a = revPoints[anchor];
                    var b = revPoints[next];
                    if (VerifyShortcuts != 0 && next < anchor - 1 && !VerifyNoHazard(a, b, in profile, reqClear))
                    {
                        illegalShortcuts++;
                    }

                    totalLen += math.length((float3)(b - a)) * Volume.VoxelSize;
                    anchor = next;
                }

                return totalLen;
            }

            private bool HasUniformSafeLos(int3 a, int3 b, in AgentProfile profile, byte reqClear, int prefVoxels)
            {
                var refArea = FastGetCell(a).AreaId;
                var reqMin = (byte)math.max(reqClear, prefVoxels);
                var diff = b - a;
                var steps = math.max(math.abs(diff.x), math.max(math.abs(diff.y), math.abs(diff.z)));
                if (steps <= 1)
                {
                    return true;
                }

                var fa = (float3)a + 0.5f;
                var fb = (float3)b + 0.5f;
                var stepVec = (fb - fa) / steps;
                var s = 1;
                while (s <= steps)
                {
                    var p = fa + stepVec * s;
                    var v = (int3)math.floor(p);
                    var node = ResolveSvoNode(v, reqMin, out var nodeArea);
                    if (node.w <= 0 || nodeArea != refArea || !profile.AllowsArea(nodeArea))
                    {
                        return false;
                    }

                    if (node.w > 1)
                    {
                        var bMin = (float3)new int3(node.x, node.y, node.z);
                        var bMax = bMin + new float3(node.w);
                        var tx =
                            stepVec.x > 1e-5f
                                ? (bMax.x - p.x) / stepVec.x
                                : (stepVec.x < -1e-5f ? (bMin.x - p.x) / stepVec.x : 1e6f);
                        var ty =
                            stepVec.y > 1e-5f
                                ? (bMax.y - p.y) / stepVec.y
                                : (stepVec.y < -1e-5f ? (bMin.y - p.y) / stepVec.y : 1e6f);
                        var tz =
                            stepVec.z > 1e-5f
                                ? (bMax.z - p.z) / stepVec.z
                                : (stepVec.z < -1e-5f ? (bMin.z - p.z) / stepVec.z : 1e6f);
                        var tExit = math.min(tx, math.min(ty, tz));
                        s += math.max(1, (int)math.floor(tExit));
                    }
                    else
                    {
                        s++;
                    }
                }

                return true;
            }

            private bool VerifyNoHazard(int3 a, int3 b, in AgentProfile profile, byte reqClear)
            {
                var startMult = profile.GetAreaCostMultiplier(FastGetCell(a).AreaId);
                var diff = b - a;
                var steps = math.max(math.abs(diff.x), math.max(math.abs(diff.y), math.abs(diff.z)));
                if (steps <= 1)
                {
                    return true;
                }

                var fa = (float3)a + 0.5f;
                var fb = (float3)b + 0.5f;
                for (var s = 1; s < steps; s++)
                {
                    var v = (int3)math.floor(math.lerp(fa, fb, s / (float)steps));
                    var c = FastGetCell(v);
                    if (!c.IsEmpty || c.Clearance < reqClear)
                    {
                        return false;
                    }

                    if (profile.GetAreaCostMultiplier(c.AreaId) > startMult * 1.5f)
                    {
                        return false;
                    }
                }

                return true;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static int3 NodeCenterVoxel(int4 node) =>
                new int3(node.x + (node.w >> 1), node.y + (node.w >> 1), node.z + (node.w >> 1));

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static bool ContainsVoxel(int4 node, int3 v) =>
                v.x >= node.x
                && v.x < node.x + node.w
                && v.y >= node.y
                && v.y < node.y + node.w
                && v.z >= node.z
                && v.z < node.z + node.w;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private float HeuristicPos(float3 pos, float3 goalPos, in AgentProfile profile) =>
                math.length(pos - goalPos) * Volume.VoxelSize * profile.MinAreaCostMultiplier;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static long PackSvoKey(int4 node) => VoxelGridCoord.PackKey(node.x, node.y, node.z);
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        public struct SpikeSurfaceOrcaStepJob : IJobParallelFor
        {
            private const int MaxOrcaLines = 10;

            [ReadOnly]
            public NativeArray<SpikeSurfaceAgent> Agents;

            [ReadOnly]
            public NativeArray<SpikeSpatialKey> SortedKeys;

            [ReadOnly]
            public NativeParallelHashMap<ulong, int2>.ReadOnly CellRanges;

            [ReadOnly]
            public NativeArray<float3> DesiredVelocities;

            [ReadOnly]
            public NativeArray<byte> NonConnectedMasks;

            public float InvCellSize;
            public float DeltaTime;
            public float VoxelSize;
            public int FrameIndex;

            [WriteOnly]
            public NativeArray<float3> OutVelocities;

            public void Execute(int index)
            {
                var self = Agents[index];
                if (self.Active == 0)
                {
                    OutVelocities[index] = float3.zero;
                    return;
                }

                OrcaMath.ComputeTangentBasis(self.Normal, out var tangentU, out var tangentV);
                var pref3 = DesiredVelocities[index];
                var velA2 = new float2(math.dot(self.Velocity, tangentU), math.dot(self.Velocity, tangentV));
                var pref2 = new float2(math.dot(pref3, tangentU), math.dot(pref3, tangentV));
                var prefLenSq = math.lengthsq(pref2);
                if (prefLenSq > 1e-4f)
                {
                    var h = (uint)index * 2654435761u ^ ((uint)FrameIndex * 2246822519u);
                    h ^= h >> 16;
                    var randUnit = (h & 0xFFFFu) * (1f / 65535f);
                    var anglePerturb = (randUnit - 0.35f) * 0.10f;
                    var s = math.sin(anglePerturb);
                    var c = math.cos(anglePerturb);
                    pref2 = new float2(pref2.x * c + pref2.y * s, -pref2.x * s + pref2.y * c);
                }

                var lines = new FixedList512Bytes<OrcaLine2D>();
                var edgeMask = NonConnectedMasks[index];
                if ((edgeMask & 1) != 0)
                {
                    lines.Add(new OrcaLine2D { Point = float2.zero, Direction = new float2(0f, -1f) });
                }

                if ((edgeMask & 2) != 0)
                {
                    lines.Add(new OrcaLine2D { Point = float2.zero, Direction = new float2(0f, 1f) });
                }

                if ((edgeMask & 4) != 0)
                {
                    lines.Add(new OrcaLine2D { Point = float2.zero, Direction = new float2(1f, 0f) });
                }

                if ((edgeMask & 8) != 0)
                {
                    lines.Add(new OrcaLine2D { Point = float2.zero, Direction = new float2(-1f, 0f) });
                }

                var numObst = lines.Length;
                var centerCell = SpatialHashHelper.WorldToCell(self.Position, InvCellSize);
                var invHorizon = 1f / 1.5f;
                var invDt = 1f / math.max(0.01f, DeltaTime);

                // Collect up to 8 closest neighbors across the local tangent neighborhood so nearest contacts are never skipped
                var absN = math.abs(self.Normal);
                var rx = absN.x > 0.98f ? 0 : 1;
                var ry = absN.y > 0.98f ? 0 : 1;
                var rz = absN.z > 0.98f ? 0 : 1;
                const int maxCloseNeighbors = 8;
                var closeIdx = new FixedList64Bytes<int>();
                var closeDistSq = new FixedList64Bytes<float>();
                var worstSlot = -1;
                var worstDistSq = 6.25f;

                for (var dz = -rz; dz <= rz; dz++)
                {
                    for (var dy = -ry; dy <= ry; dy++)
                    {
                        for (var dx = -rx; dx <= rx; dx++)
                        {
                            var key = SpatialHashHelper.PackCellKey(centerCell + new int3(dx, dy, dz));
                            if (!CellRanges.TryGetValue(key, out var range))
                            {
                                continue;
                            }

                            for (var si = range.x; si < range.x + range.y; si++)
                            {
                                var otherIdx = SortedKeys[si].Index;
                                if (otherIdx == index)
                                {
                                    continue;
                                }

                                var diff = Agents[otherIdx].Position - self.Position;
                                var dSq = math.lengthsq(diff);
                                if (dSq >= worstDistSq)
                                {
                                    continue;
                                }

                                if (closeIdx.Length < maxCloseNeighbors)
                                {
                                    closeIdx.Add(otherIdx);
                                    closeDistSq.Add(dSq);
                                    if (closeIdx.Length == maxCloseNeighbors)
                                    {
                                        worstSlot = 0;
                                        worstDistSq = closeDistSq[0];
                                        for (var k = 1; k < closeDistSq.Length; k++)
                                        {
                                            if (closeDistSq[k] > worstDistSq)
                                            {
                                                worstDistSq = closeDistSq[k];
                                                worstSlot = k;
                                            }
                                        }
                                    }
                                }
                                else
                                {
                                    closeIdx[worstSlot] = otherIdx;
                                    closeDistSq[worstSlot] = dSq;
                                    worstSlot = 0;
                                    worstDistSq = closeDistSq[0];
                                    for (var k = 1; k < closeDistSq.Length; k++)
                                    {
                                        if (closeDistSq[k] > worstDistSq)
                                        {
                                            worstDistSq = closeDistSq[k];
                                            worstSlot = k;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                for (var n = 0; n < closeIdx.Length && lines.Length < MaxOrcaLines + numObst; n++)
                {
                    var otherIdx = closeIdx[n];
                    var other = Agents[otherIdx];
                    var diff = other.Position - self.Position;
                    var normalDot = math.dot(self.Normal, other.Normal);
                    var unfoldedDiff = diff;
                    var unfoldedOtherVel = other.Velocity;
                    if (normalDot < 0.7f && normalDot > -0.7f)
                    {
                        var hingeAxis = math.normalizesafe(math.cross(other.Normal, self.Normal), tangentU);
                        var angle = math.acos(math.clamp(normalDot, -1f, 1f));
                        var rot = quaternion.AxisAngle(hingeAxis, angle);
                        unfoldedDiff = math.mul(rot, diff);
                        unfoldedOtherVel = math.mul(rot, other.Velocity);
                    }

                    var relPos2 = new float2(math.dot(unfoldedDiff, tangentU), math.dot(unfoldedDiff, tangentV));
                    var velB2 = new float2(math.dot(unfoldedOtherVel, tangentU), math.dot(unfoldedOtherVel, tangentV));
                    var resp = normalDot < 0.5f ? 0.35f : 0.5f;
                    lines.Add(
                        OrcaMath.CreateAgentOrcaLine2D(
                            relPos2,
                            velA2 - velB2,
                            velA2,
                            self.Radius + other.Radius,
                            invHorizon,
                            invDt,
                            resp,
                            index,
                            otherIdx
                        )
                    );
                }

                var safe2 = OrcaMath.SolveOrca2D(in lines, numObst, self.MaxSpeed, pref2);
                OutVelocities[index] = tangentU * safe2.x + tangentV * safe2.y;
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        public struct SpikeSurfaceSoftRepulsionJob : IJobParallelFor
        {
            [ReadOnly]
            public NativeArray<SpikeSurfaceAgent> Agents;

            [ReadOnly]
            public NativeArray<SpikeSpatialKey> SortedKeys;

            [ReadOnly]
            public NativeParallelHashMap<ulong, int2>.ReadOnly CellRanges;

            [ReadOnly]
            public NativeArray<float3> DesiredVelocities;

            [ReadOnly]
            public NativeArray<byte> NonConnectedMasks;

            public float InvCellSize;
            public float RepulsionStiffness;

            [WriteOnly]
            public NativeArray<float3> OutVelocities;

            public void Execute(int index)
            {
                var self = Agents[index];
                if (self.Active == 0)
                {
                    OutVelocities[index] = float3.zero;
                    return;
                }

                OrcaMath.ComputeTangentBasis(self.Normal, out var tangentU, out var tangentV);
                var pref3 = DesiredVelocities[index];
                var centerCell = SpatialHashHelper.WorldToCell(self.Position, InvCellSize);
                var push2 = float2.zero;

                var absN = math.abs(self.Normal);
                var rx = absN.x > 0.98f ? 0 : 1;
                var ry = absN.y > 0.98f ? 0 : 1;
                var rz = absN.z > 0.98f ? 0 : 1;

                for (var dz = -rz; dz <= rz; dz++)
                {
                    for (var dy = -ry; dy <= ry; dy++)
                    {
                        for (var dx = -rx; dx <= rx; dx++)
                        {
                            var key = SpatialHashHelper.PackCellKey(centerCell + new int3(dx, dy, dz));
                            if (!CellRanges.TryGetValue(key, out var range))
                            {
                                continue;
                            }

                            for (var si = range.x; si < range.x + range.y; si++)
                            {
                                var otherIdx = SortedKeys[si].Index;
                                if (otherIdx == index)
                                {
                                    continue;
                                }

                                var other = Agents[otherIdx];
                                var away = self.Position - other.Position;
                                var combR = self.Radius + other.Radius;
                                var distSq = math.lengthsq(away);
                                var rangeDist = combR * 1.35f;
                                if (distSq >= rangeDist * rangeDist)
                                {
                                    continue;
                                }

                                var dist = math.sqrt(math.max(1e-6f, distSq));
                                var away2 = new float2(math.dot(away, tangentU), math.dot(away, tangentV));
                                var len2 = math.length(away2);
                                var dir2 =
                                    len2 > 1e-4f
                                        ? away2 / len2
                                        : new float2((index & 1) == 0 ? 1f : -1f, (index & 2) == 0 ? 0.5f : -0.5f);
                                var lateral = new float2(-dir2.y, dir2.x);
                                var overlap = (rangeDist - dist) / math.max(0.1f, combR);
                                push2 += (dir2 + lateral * 0.35f) * (overlap * RepulsionStiffness * self.MaxSpeed);
                            }
                        }
                    }
                }

                var edgeMask = NonConnectedMasks[index];
                var pref2 = new float2(math.dot(pref3, tangentU), math.dot(pref3, tangentV)) + push2;
                if ((edgeMask & 1) != 0 && pref2.x < 0f)
                {
                    pref2.x = 0f;
                }

                if ((edgeMask & 2) != 0 && pref2.x > 0f)
                {
                    pref2.x = 0f;
                }

                if ((edgeMask & 4) != 0 && pref2.y < 0f)
                {
                    pref2.y = 0f;
                }

                if ((edgeMask & 8) != 0 && pref2.y > 0f)
                {
                    pref2.y = 0f;
                }

                var spdSq = math.lengthsq(pref2);
                if (spdSq > self.MaxSpeed * self.MaxSpeed)
                {
                    pref2 *= self.MaxSpeed * math.rsqrt(spdSq);
                }

                OutVelocities[index] = tangentU * pref2.x + tangentV * pref2.y;
            }
        }
    }
}
