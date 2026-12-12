using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace UnityKits.Pathfinding.Internal
{
    internal struct VoxelBoxChunkWrite
    {
        public int3 ChunkCoord;
        public int DynamicBase;
        public int3 LocalMin;
        public int3 LocalMax;
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstVoxelOccupancyBoxWriteJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<VoxelBoxChunkWrite> Writes;

        public byte Occupancy;
        public byte AreaId;
        public byte Flags;

        [NativeDisableParallelForRestriction]
        public NativeArray<VoxelCell> DynamicVoxels;

        public void Execute(int index)
        {
            var w = Writes[index];
            var occ = (VoxelOccupancy)Occupancy;
            var clearance = occ == VoxelOccupancy.Empty ? VoxelCell.MaxClearance : (byte)0;
            var replacement = VoxelCell.Pack(occ, 0, 0, clearance, AreaId, Flags);

            for (var lz = w.LocalMin.z; lz <= w.LocalMax.z; lz++)
            {
                for (var ly = w.LocalMin.y; ly <= w.LocalMax.y; ly++)
                {
                    for (var lx = w.LocalMin.x; lx <= w.LocalMax.x; lx++)
                    {
                        var morton = VoxelMathUnity.EncodeMorton(new int3(lx, ly, lz));
                        DynamicVoxels[w.DynamicBase + morton] = replacement;
                    }
                }
            }
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstVoxelChunkChamferJob : IJobParallelFor
    {
        public const int PaddedSize = VoxelGridCoord.ChunkSize + 2;
        public const int PaddedSlice = PaddedSize * PaddedSize;
        public const int PaddedVolume = PaddedSize * PaddedSize * PaddedSize;

        public const byte UniformMixed = 0;
        public const byte UniformEmptyDefault = 1;
        public const byte UniformSolidStatic = 2;

        [ReadOnly]
        public VoxelVolumeReadOnly Volume;

        [ReadOnly]
        public NativeArray<int3> TargetChunks;

        public byte SyncToStatic;

        [NativeDisableParallelForRestriction]
        public NativeArray<byte> ScratchDist;

        [NativeDisableParallelForRestriction]
        public NativeArray<VoxelCell> OutputCells;

        [WriteOnly]
        public NativeArray<byte> UniformResults;

        public void Execute(int chunkIndex)
        {
            var chunkCoord = TargetChunks[chunkIndex];
            var distBase = chunkIndex * PaddedVolume;
            var outBase = chunkIndex * VoxelGridCoord.VoxelsPerChunk;

            // Hoist center and 6 face neighbor slot lookups outside voxel loops to eliminate per-voxel hashing
            var centerSlot = ResolveChunkSlot(chunkCoord);
            var posXSlot = ResolveChunkSlot(chunkCoord + new int3(1, 0, 0));
            var negXSlot = ResolveChunkSlot(chunkCoord + new int3(-1, 0, 0));
            var posYSlot = ResolveChunkSlot(chunkCoord + new int3(0, 1, 0));
            var negYSlot = ResolveChunkSlot(chunkCoord + new int3(0, -1, 0));
            var posZSlot = ResolveChunkSlot(chunkCoord + new int3(0, 0, 1));
            var negZSlot = ResolveChunkSlot(chunkCoord + new int3(0, 0, -1));

            for (var i = 0; i < PaddedVolume; i++)
            {
                ScratchDist[distBase + i] = VoxelCell.MaxClearance;
            }

            if (centerSlot.DynamicDataIndex == ChunkSlot.UniformSolidIndex)
            {
                for (var lz = 0; lz < VoxelGridCoord.ChunkSize; lz++)
                {
                    var zOff = distBase + (lz + 1) * PaddedSlice;
                    for (var ly = 0; ly < VoxelGridCoord.ChunkSize; ly++)
                    {
                        var row = zOff + (ly + 1) * PaddedSize + 1;
                        for (var lx = 0; lx < VoxelGridCoord.ChunkSize; lx++)
                        {
                            ScratchDist[row + lx] = 0;
                        }
                    }
                }
            }
            else if (centerSlot.DynamicDataIndex >= 0)
            {
                var dynBase = centerSlot.DynamicDataIndex * VoxelGridCoord.VoxelsPerChunk;
                for (var lz = 0; lz < VoxelGridCoord.ChunkSize; lz++)
                {
                    var zOff = distBase + (lz + 1) * PaddedSlice;
                    for (var ly = 0; ly < VoxelGridCoord.ChunkSize; ly++)
                    {
                        var row = zOff + (ly + 1) * PaddedSize + 1;
                        for (var lx = 0; lx < VoxelGridCoord.ChunkSize; lx++)
                        {
                            var m = VoxelMathUnity.EncodeMorton(new int3(lx, ly, lz));
                            var cell = Volume.DynamicVoxels[dynBase + m];
                            ScratchDist[row + lx] = cell.IsSolid ? (byte)0 : VoxelCell.MaxClearance;
                        }
                    }
                }
            }

            SeedBorderFaceX(distBase, 0, 15, negXSlot, Volume.IsChunkInBounds(chunkCoord + new int3(-1, 0, 0)));
            SeedBorderFaceX(distBase, 17, 0, posXSlot, Volume.IsChunkInBounds(chunkCoord + new int3(1, 0, 0)));
            SeedBorderFaceY(distBase, 0, 15, negYSlot, Volume.IsChunkInBounds(chunkCoord + new int3(0, -1, 0)));
            SeedBorderFaceY(distBase, 17, 0, posYSlot, Volume.IsChunkInBounds(chunkCoord + new int3(0, 1, 0)));
            SeedBorderFaceZ(distBase, 0, 15, negZSlot, Volume.IsChunkInBounds(chunkCoord + new int3(0, 0, -1)));
            SeedBorderFaceZ(distBase, 17, 0, posZSlot, Volume.IsChunkInBounds(chunkCoord + new int3(0, 0, 1)));

            // Forward L1 Chamfer pass
            for (var pz = 1; pz < PaddedSize - 1; pz++)
            {
                var zOff = distBase + pz * PaddedSlice;
                for (var py = 1; py < PaddedSize - 1; py++)
                {
                    var row = zOff + py * PaddedSize;
                    for (var px = 1; px < PaddedSize - 1; px++)
                    {
                        var idx = row + px;
                        var d = (int)ScratchDist[idx];
                        if (d == 0)
                        {
                            continue;
                        }

                        var n1 = ScratchDist[idx - 1] + 1;
                        var n2 = ScratchDist[idx - PaddedSize] + 1;
                        var n3 = ScratchDist[idx - PaddedSlice] + 1;
                        var best = math.min(d, math.min(n1, math.min(n2, n3)));
                        ScratchDist[idx] = (byte)math.min(best, VoxelCell.MaxClearance);
                    }
                }
            }

            // Backward L1 Chamfer pass
            for (var pz = PaddedSize - 2; pz >= 1; pz--)
            {
                var zOff = distBase + pz * PaddedSlice;
                for (var py = PaddedSize - 2; py >= 1; py--)
                {
                    var row = zOff + py * PaddedSize;
                    for (var px = PaddedSize - 2; px >= 1; px--)
                    {
                        var idx = row + px;
                        var d = (int)ScratchDist[idx];
                        if (d == 0)
                        {
                            continue;
                        }

                        var n1 = ScratchDist[idx + 1] + 1;
                        var n2 = ScratchDist[idx + PaddedSize] + 1;
                        var n3 = ScratchDist[idx + PaddedSlice] + 1;
                        var best = math.min(d, math.min(n1, math.min(n2, n3)));
                        ScratchDist[idx] = (byte)math.min(best, VoxelCell.MaxClearance);
                    }
                }
            }

            var centerDynBase =
                centerSlot.DynamicDataIndex >= 0 ? centerSlot.DynamicDataIndex * VoxelGridCoord.VoxelsPerChunk : -1;
            var uniformCell =
                centerSlot.DynamicDataIndex == ChunkSlot.UniformSolidIndex
                    ? VoxelCell.SolidStaticCell
                    : VoxelCell.EmptyAir;

            var allEmptyDefault = true;
            var allSolidStatic = true;

            for (var lz = 0; lz < VoxelGridCoord.ChunkSize; lz++)
            {
                var zOff = distBase + (lz + 1) * PaddedSlice;
                for (var ly = 0; ly < VoxelGridCoord.ChunkSize; ly++)
                {
                    var pRow = zOff + (ly + 1) * PaddedSize + 1;
                    for (var lx = 0; lx < VoxelGridCoord.ChunkSize; lx++)
                    {
                        var pIdx = pRow + lx;
                        var morton = VoxelMathUnity.EncodeMorton(new int3(lx, ly, lz));
                        var existing = centerDynBase >= 0 ? Volume.DynamicVoxels[centerDynBase + morton] : uniformCell;

                        if (existing.IsSolid)
                        {
                            allEmptyDefault = false;
                            if (
                                existing.Occupancy != VoxelOccupancy.SolidStatic
                                || existing.AreaId != 0
                                || existing.Flags != 0
                            )
                            {
                                allSolidStatic = false;
                            }

                            OutputCells[outBase + morton] = existing.WithDerived(0, existing.QuantizedNormal, 0);
                            continue;
                        }

                        allSolidStatic = false;
                        byte mask = 0;
                        var normalSum = float3.zero;
                        if (ScratchDist[pIdx + 1] == 0)
                        {
                            mask |= VoxelCell.SurfacePosX;
                            normalSum.x -= 1f;
                        }

                        if (ScratchDist[pIdx - 1] == 0)
                        {
                            mask |= VoxelCell.SurfaceNegX;
                            normalSum.x += 1f;
                        }

                        if (ScratchDist[pIdx + PaddedSize] == 0)
                        {
                            mask |= VoxelCell.SurfacePosY;
                            normalSum.y -= 1f;
                        }

                        if (ScratchDist[pIdx - PaddedSize] == 0)
                        {
                            mask |= VoxelCell.SurfaceNegY;
                            normalSum.y += 1f;
                        }

                        if (ScratchDist[pIdx + PaddedSlice] == 0)
                        {
                            mask |= VoxelCell.SurfacePosZ;
                            normalSum.z -= 1f;
                        }

                        if (ScratchDist[pIdx - PaddedSlice] == 0)
                        {
                            mask |= VoxelCell.SurfaceNegZ;
                            normalSum.z += 1f;
                        }

                        var clearance = ScratchDist[pIdx];
                        if (
                            mask != 0
                            || clearance != VoxelCell.MaxClearance
                            || existing.AreaId != 0
                            || existing.Flags != 0
                        )
                        {
                            allEmptyDefault = false;
                        }

                        byte qNorm;
                        if (mask == 0)
                        {
                            qNorm = 0;
                        }
                        else if (SyncToStatic == 0 || existing.QuantizedNormal == 0)
                        {
                            qNorm = VoxelMathUnity.EncodeNormal(math.normalizesafe(normalSum, new float3(0f, 1f, 0f)));
                        }
                        else
                        {
                            qNorm = existing.QuantizedNormal;
                        }

                        OutputCells[outBase + morton] = existing.WithDerived(mask, qNorm, clearance);
                    }
                }
            }

            UniformResults[chunkIndex] = allEmptyDefault
                ? UniformEmptyDefault
                : (allSolidStatic ? UniformSolidStatic : UniformMixed);
        }

        private ChunkSlot ResolveChunkSlot(int3 coord)
        {
            if (!Volume.IsChunkInBounds(coord))
            {
                return new ChunkSlot { DynamicDataIndex = ChunkSlot.UniformAirIndex };
            }

            return Volume.ChunkMap.TryGetValue(coord, out var slot)
                ? slot
                : new ChunkSlot { DynamicDataIndex = ChunkSlot.UniformAirIndex };
        }

        private byte ReadBorderDist(ChunkSlot slot, int lx, int ly, int lz, bool inBounds)
        {
            if (!inBounds || slot.DynamicDataIndex == ChunkSlot.UniformAirIndex)
            {
                return VoxelCell.MaxClearance;
            }

            if (slot.DynamicDataIndex == ChunkSlot.UniformSolidIndex)
            {
                return 0;
            }

            var m = VoxelMathUnity.EncodeMorton(new int3(lx, ly, lz));
            var c = Volume.DynamicVoxels[slot.DynamicDataIndex * VoxelGridCoord.VoxelsPerChunk + m];
            return c.IsSolid ? (byte)0 : c.Clearance;
        }

        private void SeedBorderFaceX(int distBase, int px, int srcLx, ChunkSlot slot, bool inBounds)
        {
            for (var lz = 0; lz < VoxelGridCoord.ChunkSize; lz++)
            {
                var zOff = distBase + (lz + 1) * PaddedSlice;
                for (var ly = 0; ly < VoxelGridCoord.ChunkSize; ly++)
                {
                    ScratchDist[zOff + (ly + 1) * PaddedSize + px] = ReadBorderDist(slot, srcLx, ly, lz, inBounds);
                }
            }
        }

        private void SeedBorderFaceY(int distBase, int py, int srcLy, ChunkSlot slot, bool inBounds)
        {
            for (var lz = 0; lz < VoxelGridCoord.ChunkSize; lz++)
            {
                var row = distBase + (lz + 1) * PaddedSlice + py * PaddedSize + 1;
                for (var lx = 0; lx < VoxelGridCoord.ChunkSize; lx++)
                {
                    ScratchDist[row + lx] = ReadBorderDist(slot, lx, srcLy, lz, inBounds);
                }
            }
        }

        private void SeedBorderFaceZ(int distBase, int pz, int srcLz, ChunkSlot slot, bool inBounds)
        {
            var zOff = distBase + pz * PaddedSlice;
            for (var ly = 0; ly < VoxelGridCoord.ChunkSize; ly++)
            {
                var row = zOff + (ly + 1) * PaddedSize + 1;
                for (var lx = 0; lx < VoxelGridCoord.ChunkSize; lx++)
                {
                    ScratchDist[row + lx] = ReadBorderDist(slot, lx, ly, srcLz, inBounds);
                }
            }
        }
    }
}
