using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    internal static class CrowdBenchmarkScenarios
    {
        public const int ChunkSize = VoxelGridCoord.ChunkSize;
        public const int VoxelsPerChunk = VoxelGridCoord.VoxelsPerChunk;
        public const byte HazardAreaId = 2;
        public const byte RoadAreaId = 1;

        public static VoxelVolumeData BuildDemoOverpassScenarioA()
        {
            var volume = new VoxelVolumeData(0.75f, float3.zero, int3.zero, new int3(5, 1, 5));
            BuildDemoOverpassInternal(volume, 96, 32, 96);
            return volume;
        }

        public static VoxelVolumeData BuildUrbanCity(
            int widthX,
            int heightY,
            int depthZ,
            float voxelSize,
            bool addHazardAreas = true
        )
        {
            var chunksX = (widthX + ChunkSize - 1) / ChunkSize;
            var chunksY = (heightY + ChunkSize - 1) / ChunkSize;
            var chunksZ = (depthZ + ChunkSize - 1) / ChunkSize;

            var volume = new VoxelVolumeData(
                voxelSize,
                float3.zero,
                int3.zero,
                new int3(chunksX - 1, chunksY - 1, chunksZ - 1)
            );

            PopulateUrbanCityChunksFast(volume, chunksX, chunksY, chunksZ, addHazardAreas);
            return volume;
        }

        public static VoxelVolumeData BuildOpenSkyWithSparseTowers(int widthX, int heightY, int depthZ, float voxelSize)
        {
            var chunksX = (widthX + ChunkSize - 1) / ChunkSize;
            var chunksY = (heightY + ChunkSize - 1) / ChunkSize;
            var chunksZ = (depthZ + ChunkSize - 1) / ChunkSize;

            var volume = new VoxelVolumeData(
                voxelSize,
                float3.zero,
                int3.zero,
                new int3(chunksX - 1, chunksY - 1, chunksZ - 1)
            );

            PopulateOpenSkyChunksFast(volume, chunksX, chunksY, chunksZ);
            return volume;
        }

        public static VoxelVolumeData BuildNarrow3DMaze100m(float voxelSize = 1.0f)
        {
            const int chunksX = 8;
            const int chunksY = 2;
            const int chunksZ = 8;

            var volume = new VoxelVolumeData(
                voxelSize,
                float3.zero,
                int3.zero,
                new int3(chunksX - 1, chunksY - 1, chunksZ - 1)
            );

            PopulateNarrowMazeChunksFast(volume, chunksX, chunksY, chunksZ);
            return volume;
        }

        public static VoxelVolumeData BuildSurfaceSlitAndThinWallVolume(float voxelSize = 1.0f)
        {
            var volume = new VoxelVolumeData(voxelSize, float3.zero, int3.zero, new int3(1, 0, 1));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(31, 0, 31), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(6, 1, 4), new int3(6, 10, 24), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(8, 1, 4), new int3(8, 10, 24), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(18, 1, 6), new int3(18, 10, 22), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(22, 1, 10), new int3(26, 6, 14), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();
            return volume;
        }

        public static VoxelVolumeData BuildSurfaceDirectionCoursesVolume(float voxelSize = 1.0f)
        {
            var volume = new VoxelVolumeData(voxelSize, float3.zero, int3.zero, new int3(2, 1, 2));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(47, 0, 47), VoxelOccupancy.SolidStatic);

            for (var s = 0; s < 12; s++)
            {
                volume.SetStaticBox(new int3(4 + s, 1, 4), new int3(15, 1 + s, 12), VoxelOccupancy.SolidStatic);
            }

            var cylCenter = new float2(32.5f, 12.5f);
            const float cylRadius = 4.5f;
            for (var z = 24; z <= 40; z++)
            {
                for (var x = 24; x <= 40; x++)
                {
                    var d = math.length(new float2(x + 0.5f, z + 0.5f) - new float2(32.5f, 32.5f));
                    if (d <= cylRadius)
                    {
                        volume.SetStaticBox(new int3(x, 1, z), new int3(x, 12, z), VoxelOccupancy.SolidStatic);
                    }
                }
            }

            volume.SetStaticBox(new int3(6, 1, 24), new int3(10, 10, 28), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(10, 10, 24), new int3(20, 12, 28), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(18, 1, 24), new int3(22, 10, 28), VoxelOccupancy.SolidStatic);
            _ = cylCenter;

            volume.RebuildAllDerivedFields();
            return volume;
        }

        public static VoxelVolumeData BuildSurfaceAvoidanceCourseVolume(float voxelSize = 1.0f)
        {
            var volume = new VoxelVolumeData(voxelSize, float3.zero, int3.zero, new int3(3, 1, 3));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(63, 0, 63), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(4, 1, 8), new int3(58, 12, 10), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(4, 1, 22), new int3(58, 10, 24), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(4, 1, 28), new int3(58, 10, 30), VoxelOccupancy.SolidStatic);
            volume.SetStaticBox(new int3(12, 6, 40), new int3(52, 7, 42), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();
            return volume;
        }

        private static void BuildDemoOverpassInternal(VoxelVolumeData volume, int sizeX, int sizeY, int sizeZ)
        {
            var chunksX = sizeX / ChunkSize;
            var chunksY = sizeY / ChunkSize;
            var chunksZ = sizeZ / ChunkSize;

            var chunkCoords = new NativeList<int3>(chunksX * chunksY * chunksZ, Allocator.TempJob);
            try
            {
                for (var cz = 0; cz < chunksZ; cz++)
                {
                    for (var cy = 0; cy < chunksY; cy++)
                    {
                        for (var cx = 0; cx < chunksX; cx++)
                        {
                            var coord = new int3(cx, cy, cz);
                            if (cy > 0)
                            {
                                volume.ChunkMap[coord] = new ChunkSlot
                                {
                                    StaticDataIndex = ChunkSlot.UniformAirIndex,
                                    DynamicDataIndex = ChunkSlot.UniformAirIndex,
                                    Version = 1u,
                                };
                                continue;
                            }

                            var statSlot = AllocateChunkPair(volume, coord);
                            var statBase = statSlot.StaticDataIndex * VoxelsPerChunk;
                            var dynBase = statSlot.DynamicDataIndex * VoxelsPerChunk;

                            var job = new FillDemoChunkJob
                            {
                                ChunkCoord = coord,
                                StaticVoxels = volume.StaticVoxels.AsArray().GetSubArray(statBase, VoxelsPerChunk),
                                DynamicVoxels = volume.DynamicVoxels.AsArray().GetSubArray(dynBase, VoxelsPerChunk),
                            };
                            job.Run();
                            chunkCoords.Add(coord);
                        }
                    }
                }

                RunFastBurstDerivedRebuild(volume, chunkCoords.AsArray(), syncToStatic: true);
            }
            finally
            {
                chunkCoords.Dispose();
            }
        }

        private static void PopulateUrbanCityChunksFast(
            VoxelVolumeData volume,
            int chunksX,
            int chunksY,
            int chunksZ,
            bool addHazardAreas
        )
        {
            var totalChunks = chunksX * chunksY * chunksZ;
            var nonUniformCoords = new NativeList<int3>(totalChunks, Allocator.TempJob);
            try
            {
                for (var cz = 0; cz < chunksZ; cz++)
                {
                    for (var cy = 0; cy < chunksY; cy++)
                    {
                        for (var cx = 0; cx < chunksX; cx++)
                        {
                            var coord = new int3(cx, cy, cz);
                            var maxBuildingHeight = ComputeBlockMaxBuildingHeight(cx, cz);
                            var chunkMinY = cy * ChunkSize;

                            if (cy > 0 && chunkMinY > maxBuildingHeight + 1)
                            {
                                volume.ChunkMap[coord] = new ChunkSlot
                                {
                                    StaticDataIndex = ChunkSlot.UniformAirIndex,
                                    DynamicDataIndex = ChunkSlot.UniformAirIndex,
                                    Version = 1u,
                                };
                                continue;
                            }

                            var slot = AllocateChunkPair(volume, coord);
                            var statBase = slot.StaticDataIndex * VoxelsPerChunk;
                            var dynBase = slot.DynamicDataIndex * VoxelsPerChunk;

                            var job = new FillUrbanChunkJob
                            {
                                ChunkCoord = coord,
                                AddHazardAreas = (byte)(addHazardAreas ? 1 : 0),
                                StaticVoxels = volume.StaticVoxels.AsArray().GetSubArray(statBase, VoxelsPerChunk),
                                DynamicVoxels = volume.DynamicVoxels.AsArray().GetSubArray(dynBase, VoxelsPerChunk),
                            };
                            job.Run();
                            nonUniformCoords.Add(coord);
                        }
                    }
                }

                RunFastBurstDerivedRebuild(volume, nonUniformCoords.AsArray(), syncToStatic: true);
            }
            finally
            {
                nonUniformCoords.Dispose();
            }
        }

        private static void PopulateOpenSkyChunksFast(VoxelVolumeData volume, int chunksX, int chunksY, int chunksZ)
        {
            var nonUniformCoords = new NativeList<int3>(chunksX * chunksZ * 2, Allocator.TempJob);
            try
            {
                for (var cz = 0; cz < chunksZ; cz++)
                {
                    for (var cy = 0; cy < chunksY; cy++)
                    {
                        for (var cx = 0; cx < chunksX; cx++)
                        {
                            var coord = new int3(cx, cy, cz);
                            var hasTower = ((cx % 4) == 2) && ((cz % 4) == 2);
                            if (cy > 0 && (!hasTower || cy * ChunkSize > 34))
                            {
                                volume.ChunkMap[coord] = new ChunkSlot
                                {
                                    StaticDataIndex = ChunkSlot.UniformAirIndex,
                                    DynamicDataIndex = ChunkSlot.UniformAirIndex,
                                    Version = 1u,
                                };
                                continue;
                            }

                            var slot = AllocateChunkPair(volume, coord);
                            var statBase = slot.StaticDataIndex * VoxelsPerChunk;
                            var dynBase = slot.DynamicDataIndex * VoxelsPerChunk;
                            var job = new FillOpenSkyChunkJob
                            {
                                ChunkCoord = coord,
                                HasTower = (byte)(hasTower ? 1 : 0),
                                StaticVoxels = volume.StaticVoxels.AsArray().GetSubArray(statBase, VoxelsPerChunk),
                                DynamicVoxels = volume.DynamicVoxels.AsArray().GetSubArray(dynBase, VoxelsPerChunk),
                            };
                            job.Run();
                            nonUniformCoords.Add(coord);
                        }
                    }
                }

                RunFastBurstDerivedRebuild(volume, nonUniformCoords.AsArray(), syncToStatic: true);
            }
            finally
            {
                nonUniformCoords.Dispose();
            }
        }

        private static void PopulateNarrowMazeChunksFast(VoxelVolumeData volume, int chunksX, int chunksY, int chunksZ)
        {
            var nonUniformCoords = new NativeList<int3>(chunksX * chunksY * chunksZ, Allocator.TempJob);
            try
            {
                for (var cz = 0; cz < chunksZ; cz++)
                {
                    for (var cy = 0; cy < chunksY; cy++)
                    {
                        for (var cx = 0; cx < chunksX; cx++)
                        {
                            var coord = new int3(cx, cy, cz);
                            var slot = AllocateChunkPair(volume, coord);
                            var statBase = slot.StaticDataIndex * VoxelsPerChunk;
                            var dynBase = slot.DynamicDataIndex * VoxelsPerChunk;
                            var job = new FillNarrowMazeChunkJob
                            {
                                ChunkCoord = coord,
                                StaticVoxels = volume.StaticVoxels.AsArray().GetSubArray(statBase, VoxelsPerChunk),
                                DynamicVoxels = volume.DynamicVoxels.AsArray().GetSubArray(dynBase, VoxelsPerChunk),
                            };
                            job.Run();
                            nonUniformCoords.Add(coord);
                        }
                    }
                }

                RunFastBurstDerivedRebuild(volume, nonUniformCoords.AsArray(), syncToStatic: true);
            }
            finally
            {
                nonUniformCoords.Dispose();
            }
        }

        private static ChunkSlot AllocateChunkPair(VoxelVolumeData volume, int3 coord)
        {
            var statIdx = volume.StaticVoxels.Length / VoxelsPerChunk;
            var dynIdx = volume.DynamicVoxels.Length / VoxelsPerChunk;
            volume.StaticVoxels.ResizeUninitialized(volume.StaticVoxels.Length + VoxelsPerChunk);
            volume.DynamicVoxels.ResizeUninitialized(volume.DynamicVoxels.Length + VoxelsPerChunk);

            var slot = new ChunkSlot
            {
                StaticDataIndex = statIdx,
                DynamicDataIndex = dynIdx,
                Version = 1u,
            };
            volume.ChunkMap[coord] = slot;
            return slot;
        }

        private static int ComputeBlockMaxBuildingHeight(int cx, int cz)
        {
            var hash = (uint)(cx * 73856093 ^ cz * 19349663);
            var bucket = hash % 10u;
            if (bucket < 4u)
            {
                return 0;
            }

            if (bucket < 7u)
            {
                return 14;
            }

            if (bucket < 9u)
            {
                return 28;
            }

            return 44;
        }

        public static void RunFastBurstDerivedRebuild(
            VoxelVolumeData volume,
            NativeArray<int3> targetChunks,
            bool syncToStatic
        )
        {
            if (targetChunks.Length == 0)
            {
                return;
            }

            var ro = volume.AsReadOnly();
            var scratch = new NativeArray<byte>(targetChunks.Length * 18 * 18 * 18, Allocator.TempJob);
            var outCells = new NativeArray<VoxelCell>(targetChunks.Length * VoxelsPerChunk, Allocator.TempJob);
            try
            {
                var job = new BurstChunkChamferJob
                {
                    Volume = ro,
                    TargetChunks = targetChunks,
                    ScratchDist = scratch,
                    OutputCells = outCells,
                };
                job.Schedule(targetChunks.Length, 1).Complete();

                for (var i = 0; i < targetChunks.Length; i++)
                {
                    var coord = targetChunks[i];
                    if (!volume.ChunkMap.TryGetValue(coord, out var slot) || slot.DynamicDataIndex < 0)
                    {
                        continue;
                    }

                    var srcBase = i * VoxelsPerChunk;
                    var dynBase = slot.DynamicDataIndex * VoxelsPerChunk;
                    NativeArray<VoxelCell>.Copy(
                        outCells,
                        srcBase,
                        volume.DynamicVoxels.AsArray(),
                        dynBase,
                        VoxelsPerChunk
                    );
                    if (syncToStatic && slot.StaticDataIndex >= 0)
                    {
                        var statBase = slot.StaticDataIndex * VoxelsPerChunk;
                        NativeArray<VoxelCell>.Copy(
                            outCells,
                            srcBase,
                            volume.StaticVoxels.AsArray(),
                            statBase,
                            VoxelsPerChunk
                        );
                    }

                    slot.Version = slot.Version == uint.MaxValue ? 1u : slot.Version + 1u;
                    volume.ChunkMap[coord] = slot;
                }
            }
            finally
            {
                scratch.Dispose();
                outCells.Dispose();
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        private struct FillDemoChunkJob : IJob
        {
            public int3 ChunkCoord;
            public NativeArray<VoxelCell> StaticVoxels;
            public NativeArray<VoxelCell> DynamicVoxels;

            public void Execute()
            {
                var origin = ChunkCoord * ChunkSize;
                for (var lz = 0; lz < ChunkSize; lz++)
                {
                    for (var ly = 0; ly < ChunkSize; ly++)
                    {
                        for (var lx = 0; lx < ChunkSize; lx++)
                        {
                            var v = origin + new int3(lx, ly, lz);
                            var solid = v.y == 0;
                            if (!solid && v.y == 6 && v.x >= 20 && v.x <= 75 && v.z >= 40 && v.z <= 55)
                            {
                                solid = true;
                            }

                            if (!solid && v.y >= 1 && v.y <= 10 && v.x >= 44 && v.x <= 50 && v.z >= 20 && v.z <= 26)
                            {
                                solid = true;
                            }

                            var cell = solid ? VoxelCell.SolidStaticCell : VoxelCell.EmptyAir;
                            var m = VoxelMathUnity.EncodeMorton(new int3(lx, ly, lz));
                            StaticVoxels[m] = cell;
                            DynamicVoxels[m] = cell;
                        }
                    }
                }
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        private struct FillUrbanChunkJob : IJob
        {
            public int3 ChunkCoord;
            public byte AddHazardAreas;
            public NativeArray<VoxelCell> StaticVoxels;
            public NativeArray<VoxelCell> DynamicVoxels;

            public void Execute()
            {
                var origin = ChunkCoord * ChunkSize;
                var hash = (uint)(ChunkCoord.x * 73856093 ^ ChunkCoord.z * 19349663);
                var bucket = hash % 10u;
                var buildingHeight = bucket < 4u ? 0 : (bucket < 7u ? 14 : (bucket < 9u ? 28 : 44));
                var hasOverpass = ((ChunkCoord.x & 3) == 1) && ((ChunkCoord.z & 1) == 0);
                var isHazardBlock = AddHazardAreas != 0 && ((ChunkCoord.x + ChunkCoord.z) % 5 == 0);

                for (var lz = 0; lz < ChunkSize; lz++)
                {
                    for (var ly = 0; ly < ChunkSize; ly++)
                    {
                        for (var lx = 0; lx < ChunkSize; lx++)
                        {
                            var wy = origin.y + ly;
                            var solid = wy == 0;

                            if (!solid && buildingHeight > 0 && wy <= buildingHeight)
                            {
                                var inFootprint = lx >= 3 && lx <= 12 && lz >= 3 && lz <= 12;
                                if (inFootprint)
                                {
                                    solid = true;
                                }
                            }

                            if (!solid && hasOverpass && wy == 6 && lx >= 0 && lx <= 15 && lz >= 6 && lz <= 9)
                            {
                                solid = true;
                            }

                            byte areaId = 0;
                            if (
                                !solid
                                && isHazardBlock
                                && wy >= 1
                                && wy <= 20
                                && lx >= 1
                                && lx <= 14
                                && lz >= 1
                                && lz <= 14
                            )
                            {
                                areaId = HazardAreaId;
                            }
                            else if (!solid && wy == 1 && (lx <= 2 || lz <= 2))
                            {
                                areaId = RoadAreaId;
                            }

                            var cell = solid
                                ? VoxelCell.SolidStaticCell
                                : VoxelCell.Pack(VoxelOccupancy.Empty, 0, 0, VoxelCell.MaxClearance, areaId, 0);
                            var m = VoxelMathUnity.EncodeMorton(new int3(lx, ly, lz));
                            StaticVoxels[m] = cell;
                            DynamicVoxels[m] = cell;
                        }
                    }
                }
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        private struct FillOpenSkyChunkJob : IJob
        {
            public int3 ChunkCoord;
            public byte HasTower;
            public NativeArray<VoxelCell> StaticVoxels;
            public NativeArray<VoxelCell> DynamicVoxels;

            public void Execute()
            {
                var origin = ChunkCoord * ChunkSize;
                for (var lz = 0; lz < ChunkSize; lz++)
                {
                    for (var ly = 0; ly < ChunkSize; ly++)
                    {
                        for (var lx = 0; lx < ChunkSize; lx++)
                        {
                            var wy = origin.y + ly;
                            var solid = wy == 0;
                            if (!solid && HasTower != 0 && wy <= 32 && lx >= 5 && lx <= 10 && lz >= 5 && lz <= 10)
                            {
                                solid = true;
                            }

                            var cell = solid ? VoxelCell.SolidStaticCell : VoxelCell.EmptyAir;
                            var m = VoxelMathUnity.EncodeMorton(new int3(lx, ly, lz));
                            StaticVoxels[m] = cell;
                            DynamicVoxels[m] = cell;
                        }
                    }
                }
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        private struct FillNarrowMazeChunkJob : IJob
        {
            public int3 ChunkCoord;
            public NativeArray<VoxelCell> StaticVoxels;
            public NativeArray<VoxelCell> DynamicVoxels;

            public void Execute()
            {
                var origin = ChunkCoord * ChunkSize;
                for (var lz = 0; lz < ChunkSize; lz++)
                {
                    for (var ly = 0; ly < ChunkSize; ly++)
                    {
                        for (var lx = 0; lx < ChunkSize; lx++)
                        {
                            var wx = origin.x + lx;
                            var wy = origin.y + ly;
                            var wz = origin.z + lz;

                            var solid = wy == 0 || wy == 31;
                            if (!solid)
                            {
                                var wallX = (wx % 4) == 0;
                                var wallZ = (wz % 4) == 0;
                                var wallY = (wy % 5) == 0;
                                var gateX = ((wz / 4 + wy / 5) & 1) == 0 && (wz % 4) >= 1 && (wz % 4) <= 2;
                                var gateZ = ((wx / 4 + wy / 5) & 1) == 1 && (wx % 4) >= 1 && (wx % 4) <= 2;
                                var shaftY =
                                    ((wx / 4 + wz / 4) % 3) == 0
                                    && (wx % 4) >= 1
                                    && (wx % 4) <= 2
                                    && (wz % 4) >= 1
                                    && (wz % 4) <= 2;
                                if ((wallX && !gateX) || (wallZ && !gateZ) || (wallY && !shaftY))
                                {
                                    solid = true;
                                }
                            }

                            var cell = solid ? VoxelCell.SolidStaticCell : VoxelCell.EmptyAir;
                            var m = VoxelMathUnity.EncodeMorton(new int3(lx, ly, lz));
                            StaticVoxels[m] = cell;
                            DynamicVoxels[m] = cell;
                        }
                    }
                }
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
        internal struct BurstChunkChamferJob : IJobParallelFor
        {
            private const int PaddedSize = 18;
            private const int PaddedSlice = PaddedSize * PaddedSize;
            private const int PaddedVolume = PaddedSize * PaddedSize * PaddedSize;

            [ReadOnly]
            public VoxelVolumeReadOnly Volume;

            [ReadOnly]
            public NativeArray<int3> TargetChunks;

            [NativeDisableParallelForRestriction]
            public NativeArray<byte> ScratchDist;

            [NativeDisableParallelForRestriction]
            public NativeArray<VoxelCell> OutputCells;

            public void Execute(int chunkIndex)
            {
                var chunkCoord = TargetChunks[chunkIndex];
                var distBase = chunkIndex * PaddedVolume;
                var outBase = chunkIndex * VoxelsPerChunk;

                // Resolve center chunk and 6 face neighbors once instead of per-voxel hash lookups
                var centerSlot = ResolveChunkSlot(chunkCoord);
                var posXSlot = ResolveChunkSlot(chunkCoord + new int3(1, 0, 0));
                var negXSlot = ResolveChunkSlot(chunkCoord + new int3(-1, 0, 0));
                var posYSlot = ResolveChunkSlot(chunkCoord + new int3(0, 1, 0));
                var negYSlot = ResolveChunkSlot(chunkCoord + new int3(0, -1, 0));
                var posZSlot = ResolveChunkSlot(chunkCoord + new int3(0, 0, 1));
                var negZSlot = ResolveChunkSlot(chunkCoord + new int3(0, 0, -1));

                // Initialize full 18x18x18 padded buffer to MaxClearance
                for (var i = 0; i < PaddedVolume; i++)
                {
                    ScratchDist[distBase + i] = VoxelCell.MaxClearance;
                }

                // Seed interior 16x16x16 from center chunk
                if (centerSlot.DynamicDataIndex == ChunkSlot.UniformSolidIndex)
                {
                    for (var lz = 0; lz < ChunkSize; lz++)
                    {
                        var zOff = distBase + (lz + 1) * PaddedSlice;
                        for (var ly = 0; ly < ChunkSize; ly++)
                        {
                            var row = zOff + (ly + 1) * PaddedSize + 1;
                            for (var lx = 0; lx < ChunkSize; lx++)
                            {
                                ScratchDist[row + lx] = 0;
                            }
                        }
                    }
                }
                else if (centerSlot.DynamicDataIndex >= 0)
                {
                    var dynBase = centerSlot.DynamicDataIndex * VoxelsPerChunk;
                    for (var lz = 0; lz < ChunkSize; lz++)
                    {
                        var zOff = distBase + (lz + 1) * PaddedSlice;
                        for (var ly = 0; ly < ChunkSize; ly++)
                        {
                            var row = zOff + (ly + 1) * PaddedSize + 1;
                            for (var lx = 0; lx < ChunkSize; lx++)
                            {
                                var m = VoxelMathUnity.EncodeMorton(new int3(lx, ly, lz));
                                var cell = Volume.DynamicVoxels[dynBase + m];
                                ScratchDist[row + lx] = cell.IsSolid ? (byte)0 : VoxelCell.MaxClearance;
                            }
                        }
                    }
                }

                // Seed 6 face border planes
                SeedBorderFaceX(distBase, 0, 15, negXSlot, Volume.IsChunkInBounds(chunkCoord + new int3(-1, 0, 0)));
                SeedBorderFaceX(distBase, 17, 0, posXSlot, Volume.IsChunkInBounds(chunkCoord + new int3(1, 0, 0)));
                SeedBorderFaceY(distBase, 0, 15, negYSlot, Volume.IsChunkInBounds(chunkCoord + new int3(0, -1, 0)));
                SeedBorderFaceY(distBase, 17, 0, posYSlot, Volume.IsChunkInBounds(chunkCoord + new int3(0, 1, 0)));
                SeedBorderFaceZ(distBase, 0, 15, negZSlot, Volume.IsChunkInBounds(chunkCoord + new int3(0, 0, -1)));
                SeedBorderFaceZ(distBase, 17, 0, posZSlot, Volume.IsChunkInBounds(chunkCoord + new int3(0, 0, 1)));

                // Pass 1: Forward Chamfer L1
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

                // Pass 2: Backward Chamfer L1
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

                // Write back derived cells directly from center chunk array
                var centerDynBase =
                    centerSlot.DynamicDataIndex >= 0 ? centerSlot.DynamicDataIndex * VoxelsPerChunk : -1;
                var uniformCell =
                    centerSlot.DynamicDataIndex == ChunkSlot.UniformSolidIndex
                        ? VoxelCell.SolidStaticCell
                        : VoxelCell.EmptyAir;

                for (var lz = 0; lz < ChunkSize; lz++)
                {
                    var zOff = distBase + (lz + 1) * PaddedSlice;
                    for (var ly = 0; ly < ChunkSize; ly++)
                    {
                        var pRow = zOff + (ly + 1) * PaddedSize + 1;
                        for (var lx = 0; lx < ChunkSize; lx++)
                        {
                            var pIdx = pRow + lx;
                            var morton = VoxelMathUnity.EncodeMorton(new int3(lx, ly, lz));
                            var existing =
                                centerDynBase >= 0 ? Volume.DynamicVoxels[centerDynBase + morton] : uniformCell;

                            if (existing.IsSolid)
                            {
                                OutputCells[outBase + morton] = existing.WithDerived(0, existing.QuantizedNormal, 0);
                                continue;
                            }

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

                            byte qNorm = 0;
                            if (mask != 0)
                            {
                                qNorm = VoxelMathUnity.EncodeNormal(
                                    math.normalizesafe(normalSum, new float3(0f, 1f, 0f))
                                );
                            }

                            OutputCells[outBase + morton] = existing.WithDerived(mask, qNorm, ScratchDist[pIdx]);
                        }
                    }
                }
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
                var c = Volume.DynamicVoxels[slot.DynamicDataIndex * VoxelsPerChunk + m];
                return c.IsSolid ? (byte)0 : c.Clearance;
            }

            private void SeedBorderFaceX(int distBase, int px, int srcLx, ChunkSlot slot, bool inBounds)
            {
                for (var lz = 0; lz < ChunkSize; lz++)
                {
                    var zOff = distBase + (lz + 1) * PaddedSlice;
                    for (var ly = 0; ly < ChunkSize; ly++)
                    {
                        ScratchDist[zOff + (ly + 1) * PaddedSize + px] = ReadBorderDist(slot, srcLx, ly, lz, inBounds);
                    }
                }
            }

            private void SeedBorderFaceY(int distBase, int py, int srcLy, ChunkSlot slot, bool inBounds)
            {
                for (var lz = 0; lz < ChunkSize; lz++)
                {
                    var row = distBase + (lz + 1) * PaddedSlice + py * PaddedSize + 1;
                    for (var lx = 0; lx < ChunkSize; lx++)
                    {
                        ScratchDist[row + lx] = ReadBorderDist(slot, lx, srcLy, lz, inBounds);
                    }
                }
            }

            private void SeedBorderFaceZ(int distBase, int pz, int srcLz, ChunkSlot slot, bool inBounds)
            {
                var zOff = distBase + pz * PaddedSlice;
                for (var ly = 0; ly < ChunkSize; ly++)
                {
                    var row = zOff + (ly + 1) * PaddedSize + 1;
                    for (var lx = 0; lx < ChunkSize; lx++)
                    {
                        ScratchDist[row + lx] = ReadBorderDist(slot, lx, ly, srcLz, inBounds);
                    }
                }
            }
        }
    }
}
