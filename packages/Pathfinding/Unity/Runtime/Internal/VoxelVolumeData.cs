using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace UnityKits.Pathfinding.Internal
{
    internal struct ChunkSlot
    {
        public const int UniformAirIndex = -1;
        public const int UniformSolidIndex = -2;

        public int StaticDataIndex;
        public int DynamicDataIndex;
        public uint Version;

        public bool IsStaticUniformAir => StaticDataIndex == UniformAirIndex;
        public bool IsStaticUniformSolid => StaticDataIndex == UniformSolidIndex;
        public bool IsDynamicUniformAir => DynamicDataIndex == UniformAirIndex;
        public bool IsDynamicUniformSolid => DynamicDataIndex == UniformSolidIndex;
    }

    internal struct VoxelVolumeReadOnly
    {
        [ReadOnly]
        public NativeParallelHashMap<int3, ChunkSlot>.ReadOnly ChunkMap;

        [ReadOnly]
        public NativeArray<VoxelCell> DynamicVoxels;

        public float VoxelSize;
        public float InvVoxelSize;
        public float3 Origin;
        public int3 MinChunk;
        public int3 MaxChunk;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsChunkInBounds(int3 chunkCoord) =>
            math.all(chunkCoord >= MinChunk) && math.all(chunkCoord <= MaxChunk);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsVoxelInBounds(int3 voxelCoord)
        {
            var chunkCoord = VoxelMathUnity.VoxelToChunk(voxelCoord);
            return IsChunkInBounds(chunkCoord);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public VoxelCell GetCell(int3 voxelCoord)
        {
            var chunkCoord = VoxelMathUnity.VoxelToChunk(voxelCoord);
            if (!IsChunkInBounds(chunkCoord))
            {
                return VoxelCell.SolidStaticCell;
            }

            if (!ChunkMap.TryGetValue(chunkCoord, out var slot))
            {
                return VoxelCell.EmptyAir;
            }

            if (slot.DynamicDataIndex == ChunkSlot.UniformAirIndex)
            {
                return VoxelCell.EmptyAir;
            }

            if (slot.DynamicDataIndex == ChunkSlot.UniformSolidIndex)
            {
                return VoxelCell.SolidStaticCell;
            }

            var local = VoxelMathUnity.VoxelToLocal(voxelCoord);
            var morton = VoxelMathUnity.EncodeMorton(local);
            return DynamicVoxels[slot.DynamicDataIndex * VoxelGridCoord.VoxelsPerChunk + morton];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint GetChunkVersion(int3 chunkCoord) =>
            ChunkMap.TryGetValue(chunkCoord, out var slot) ? slot.Version : 0u;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int3 WorldToVoxel(float3 worldPos) => VoxelMathUnity.WorldToVoxel(worldPos, Origin, InvVoxelSize);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float3 VoxelCenterToWorld(int3 voxelCoord) =>
            VoxelMathUnity.VoxelCenterToWorld(voxelCoord, Origin, VoxelSize);
    }

    internal sealed class VoxelVolumeData : IDisposable
    {
        private const int ChunkGrowthStep = 64;

        private NativeParallelHashMap<int3, ChunkSlot> _chunkMap;
        private NativeArray<VoxelCell> _staticVoxels;
        private NativeArray<VoxelCell> _dynamicVoxels;
        private int _staticVoxelLength;
        private int _dynamicVoxelLength;
        private NativeList<int> _freeDynamicSlots;
        private NativeList<byte> _burstChamferScratch;
        private NativeList<VoxelCell> _burstOutputCells;
        private NativeList<byte> _burstUniformFlags;
        private NativeList<VoxelBoxChunkWrite> _burstBoxWrites;
        private NativeList<int3> _burstTargetChunks;
        private bool _disposed;

        public float VoxelSize { get; }
        public float InvVoxelSize { get; }
        public float3 Origin { get; }
        public int3 MinChunk { get; }
        public int3 MaxChunk { get; }
        public float3 StoredSizeMeters =>
            (float3)((MaxChunk - MinChunk + new int3(1)) * VoxelGridCoord.ChunkSize) * VoxelSize;
        public float3 LogicalSizeMeters { get; private set; }
        public bool HasExplicitLogicalSize { get; private set; }
        public uint WorldVersion { get; private set; }
        public int AllocatedStaticChunkCount => _staticVoxelLength / VoxelGridCoord.VoxelsPerChunk;
        public int AllocatedDynamicChunkCount =>
            (_dynamicVoxelLength / VoxelGridCoord.VoxelsPerChunk) - _freeDynamicSlots.Length;
        public int TotalChunkCount => _chunkMap.Count();

        public VoxelVolumeData(
            float voxelSize,
            float3 origin,
            int3 minChunk,
            int3 maxChunk,
            float3? logicalSizeMeters = null
        )
        {
            VoxelSize = math.max(0.05f, voxelSize);
            InvVoxelSize = 1f / VoxelSize;
            Origin = origin;
            MinChunk = minChunk;
            MaxChunk = math.max(minChunk, maxChunk);
            if (logicalSizeMeters.HasValue)
            {
                LogicalSizeMeters = logicalSizeMeters.Value;
                HasExplicitLogicalSize = true;
            }
            else
            {
                LogicalSizeMeters = StoredSizeMeters;
                HasExplicitLogicalSize = false;
            }

            WorldVersion = 1u;

            var dims = MaxChunk - MinChunk + new int3(1);
            var initialCapacity = math.clamp(dims.x * dims.y * dims.z, 16, 4096);
            try
            {
                _chunkMap = new NativeParallelHashMap<int3, ChunkSlot>(initialCapacity, Allocator.Persistent);
                _staticVoxels = new NativeArray<VoxelCell>(VoxelGridCoord.VoxelsPerChunk * 4, Allocator.Persistent);
                _dynamicVoxels = new NativeArray<VoxelCell>(VoxelGridCoord.VoxelsPerChunk * 4, Allocator.Persistent);
                _staticVoxelLength = 0;
                _dynamicVoxelLength = 0;
                _freeDynamicSlots = new NativeList<int>(16, Allocator.Persistent);
                _burstChamferScratch = new NativeList<byte>(
                    BurstVoxelChunkChamferJob.PaddedVolume * 4,
                    Allocator.Persistent
                );
                _burstOutputCells = new NativeList<VoxelCell>(VoxelGridCoord.VoxelsPerChunk * 4, Allocator.Persistent);
                _burstUniformFlags = new NativeList<byte>(16, Allocator.Persistent);
                _burstBoxWrites = new NativeList<VoxelBoxChunkWrite>(16, Allocator.Persistent);
                _burstTargetChunks = new NativeList<int3>(16, Allocator.Persistent);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void SetLogicalSizeMeters(float3 logicalSizeMeters)
        {
            LogicalSizeMeters = logicalSizeMeters;
            HasExplicitLogicalSize = true;
        }

        // Preallocates exact static & dynamic chunk capacity before bulk load to avoid 2x transient reallocation peaks.
        public void PreallocateDenseChunkCapacity(int denseChunkCount)
        {
            if (denseChunkCount <= 0)
            {
                return;
            }

            var requiredVoxels = denseChunkCount * VoxelGridCoord.VoxelsPerChunk;
            if (_staticVoxelLength == 0 && _staticVoxels.Length < requiredVoxels)
            {
                _staticVoxels.Dispose();
                _staticVoxels = new NativeArray<VoxelCell>(requiredVoxels, Allocator.Persistent);
            }

            if (_dynamicVoxelLength == 0 && _dynamicVoxels.Length < requiredVoxels)
            {
                _dynamicVoxels.Dispose();
                _dynamicVoxels = new NativeArray<VoxelCell>(requiredVoxels, Allocator.Persistent);
            }
        }

        public bool IsChunkInBounds(int3 chunkCoord) =>
            math.all(chunkCoord >= MinChunk) && math.all(chunkCoord <= MaxChunk);

        public bool IsVoxelInBounds(int3 voxelCoord) => IsChunkInBounds(VoxelMathUnity.VoxelToChunk(voxelCoord));

        public VoxelVolumeReadOnly AsReadOnly() =>
            new()
            {
                ChunkMap = _chunkMap.AsReadOnly(),
                DynamicVoxels = _dynamicVoxels.GetSubArray(0, _dynamicVoxelLength),
                VoxelSize = VoxelSize,
                InvVoxelSize = InvVoxelSize,
                Origin = Origin,
                MinChunk = MinChunk,
                MaxChunk = MaxChunk,
            };

        internal ref NativeParallelHashMap<int3, ChunkSlot> ChunkMap => ref _chunkMap;
        internal ref NativeArray<VoxelCell> StaticVoxels => ref _staticVoxels;
        internal ref NativeArray<VoxelCell> DynamicVoxels => ref _dynamicVoxels;
        internal int StaticVoxelLength => _staticVoxelLength;
        internal int DynamicVoxelLength => _dynamicVoxelLength;

        internal int AllocateStaticChunkSlotRaw() => AllocateStaticSlot();

        internal int AllocateDynamicChunkSlotRaw() => AllocateDynamicSlot();

        public void SetStaticVoxel(
            int3 voxelCoord,
            VoxelOccupancy occupancy,
            byte areaId = 0,
            byte quantizedNormal = 0,
            byte flags = 0
        )
        {
            var chunkCoord = VoxelMathUnity.VoxelToChunk(voxelCoord);
            if (!IsChunkInBounds(chunkCoord))
            {
                return;
            }

            var slot = EnsureStaticAllocated(chunkCoord);
            var local = VoxelMathUnity.VoxelToLocal(voxelCoord);
            var morton = VoxelMathUnity.EncodeMorton(local);
            var cell = VoxelCell.Pack(
                occupancy,
                0,
                quantizedNormal,
                occupancy == VoxelOccupancy.Empty ? VoxelCell.MaxClearance : (byte)0,
                areaId,
                flags
            );
            _staticVoxels[slot.StaticDataIndex * VoxelGridCoord.VoxelsPerChunk + morton] = cell;
            if (slot.DynamicDataIndex >= 0)
            {
                _dynamicVoxels[slot.DynamicDataIndex * VoxelGridCoord.VoxelsPerChunk + morton] = cell;
            }
        }

        public void SetStaticBox(int3 minVoxel, int3 maxVoxelInclusive, VoxelOccupancy occupancy, byte areaId = 0)
        {
            for (var z = minVoxel.z; z <= maxVoxelInclusive.z; z++)
            {
                for (var y = minVoxel.y; y <= maxVoxelInclusive.y; y++)
                {
                    for (var x = minVoxel.x; x <= maxVoxelInclusive.x; x++)
                    {
                        SetStaticVoxel(new int3(x, y, z), occupancy, areaId);
                    }
                }
            }
        }

        public VoxelCell GetDynamicCell(int3 voxelCoord)
        {
            var chunkCoord = VoxelMathUnity.VoxelToChunk(voxelCoord);
            if (!IsChunkInBounds(chunkCoord))
            {
                return VoxelCell.SolidStaticCell;
            }

            if (!_chunkMap.TryGetValue(chunkCoord, out var slot))
            {
                return VoxelCell.EmptyAir;
            }

            if (slot.DynamicDataIndex == ChunkSlot.UniformAirIndex)
            {
                return VoxelCell.EmptyAir;
            }

            if (slot.DynamicDataIndex == ChunkSlot.UniformSolidIndex)
            {
                return VoxelCell.SolidStaticCell;
            }

            var local = VoxelMathUnity.VoxelToLocal(voxelCoord);
            return _dynamicVoxels[
                slot.DynamicDataIndex * VoxelGridCoord.VoxelsPerChunk + VoxelMathUnity.EncodeMorton(local)
            ];
        }

        public VoxelCell GetStaticCell(int3 voxelCoord)
        {
            var chunkCoord = VoxelMathUnity.VoxelToChunk(voxelCoord);
            if (!IsChunkInBounds(chunkCoord))
            {
                return VoxelCell.SolidStaticCell;
            }

            if (!_chunkMap.TryGetValue(chunkCoord, out var slot))
            {
                return VoxelCell.EmptyAir;
            }

            if (slot.StaticDataIndex == ChunkSlot.UniformAirIndex)
            {
                return VoxelCell.EmptyAir;
            }

            if (slot.StaticDataIndex == ChunkSlot.UniformSolidIndex)
            {
                return VoxelCell.SolidStaticCell;
            }

            var local = VoxelMathUnity.VoxelToLocal(voxelCoord);
            return _staticVoxels[
                slot.StaticDataIndex * VoxelGridCoord.VoxelsPerChunk + VoxelMathUnity.EncodeMorton(local)
            ];
        }

        public void CopyStaticToDynamicAll()
        {
            var keys = _chunkMap.GetKeyArray(Allocator.Temp);
            try
            {
                for (var i = 0; i < keys.Length; i++)
                {
                    RestoreDynamicChunkFromStatic(keys[i]);
                }
            }
            finally
            {
                keys.Dispose();
            }
        }

        public void RestoreDynamicChunkFromStatic(int3 chunkCoord)
        {
            if (!_chunkMap.TryGetValue(chunkCoord, out var slot))
            {
                return;
            }

            if (slot.StaticDataIndex < 0)
            {
                if (slot.DynamicDataIndex >= 0)
                {
                    _freeDynamicSlots.Add(slot.DynamicDataIndex);
                }

                slot.DynamicDataIndex = slot.StaticDataIndex;
                _chunkMap[chunkCoord] = slot;
                return;
            }

            if (slot.DynamicDataIndex < 0)
            {
                slot.DynamicDataIndex = AllocateDynamicSlot();
            }

            var srcBase = slot.StaticDataIndex * VoxelGridCoord.VoxelsPerChunk;
            var dstBase = slot.DynamicDataIndex * VoxelGridCoord.VoxelsPerChunk;
            for (var m = 0; m < VoxelGridCoord.VoxelsPerChunk; m++)
            {
                _dynamicVoxels[dstBase + m] = _staticVoxels[srcBase + m];
            }

            _chunkMap[chunkCoord] = slot;
        }

        public int EnsureDynamicAllocated(int3 chunkCoord)
        {
            if (!_chunkMap.TryGetValue(chunkCoord, out var slot))
            {
                var dynIndex = AllocateDynamicSlot();
                FillRange(_dynamicVoxels, dynIndex, VoxelCell.EmptyAir);
                slot = new ChunkSlot
                {
                    StaticDataIndex = ChunkSlot.UniformAirIndex,
                    DynamicDataIndex = dynIndex,
                    Version = 1u,
                };
                AddChunkSlot(chunkCoord, slot);
                return dynIndex;
            }

            if (slot.DynamicDataIndex >= 0)
            {
                return slot.DynamicDataIndex;
            }

            var newDynIndex = AllocateDynamicSlot();
            var fillCell =
                slot.DynamicDataIndex == ChunkSlot.UniformSolidIndex ? VoxelCell.SolidStaticCell : VoxelCell.EmptyAir;
            FillRange(_dynamicVoxels, newDynIndex, fillCell);
            slot.DynamicDataIndex = newDynIndex;
            _chunkMap[chunkCoord] = slot;
            return newDynIndex;
        }

        public void RebuildAllDerivedFields()
        {
            // Ensure chunks adjacent to solid chunks are also registered so surface masks & clearance propagate.
            var existingKeys = _chunkMap.GetKeyArray(Allocator.Temp);
            var toEnsure = new NativeList<int3>(existingKeys.Length * 7, Allocator.Temp);
            try
            {
                for (var i = 0; i < existingKeys.Length; i++)
                {
                    var c = existingKeys[i];
                    toEnsure.Add(c);
                    for (var dz = -1; dz <= 1; dz++)
                    {
                        for (var dy = -1; dy <= 1; dy++)
                        {
                            for (var dx = -1; dx <= 1; dx++)
                            {
                                var nc = c + new int3(dx, dy, dz);
                                if (IsChunkInBounds(nc) && !_chunkMap.ContainsKey(nc))
                                {
                                    toEnsure.Add(nc);
                                }
                            }
                        }
                    }
                }

                for (var i = 0; i < toEnsure.Length; i++)
                {
                    var c = toEnsure[i];
                    if (!_chunkMap.ContainsKey(c))
                    {
                        AddChunkSlot(
                            c,
                            new ChunkSlot
                            {
                                StaticDataIndex = ChunkSlot.UniformAirIndex,
                                DynamicDataIndex = ChunkSlot.UniformAirIndex,
                                Version = 1u,
                            }
                        );
                    }
                }
            }
            finally
            {
                existingKeys.Dispose();
                toEnsure.Dispose();
            }

            CopyStaticToDynamicAll();

            var allChunks = _chunkMap.GetKeyArray(Allocator.Temp);
            try
            {
                RebuildDerivedFieldsForChunks(allChunks, syncToStatic: true);
            }
            finally
            {
                allChunks.Dispose();
            }

            CompactStorage();
            WorldVersion++;
        }

        public void RebuildDerivedFieldsForChunks(NativeArray<int3> targetChunks, bool syncToStatic)
        {
            if (targetChunks.Length == 0)
            {
                return;
            }

            var minC = targetChunks[0];
            var maxC = targetChunks[0];
            for (var i = 1; i < targetChunks.Length; i++)
            {
                minC = math.min(minC, targetChunks[i]);
                maxC = math.max(maxC, targetChunks[i]);
            }

            // Compute surface masks and initial clearance: 0 for solid, 1 for adjacent empty, 63 otherwise
            var minV = minC * VoxelGridCoord.ChunkSize;
            var maxV = (maxC + new int3(1)) * VoxelGridCoord.ChunkSize - new int3(1);
            var size = maxV - minV + new int3(1);
            var totalVoxels = (long)size.x * size.y * size.z;

            // For huge maps where targetChunks are sparse, process per-chunk; for compact regions use fast 2-pass Chamfer.
            var useRegionChamfer = totalVoxels > 0L && totalVoxels <= 512L * 1024L;
            if (useRegionChamfer)
            {
                RebuildRegionDerived(minV, maxV, size, targetChunks, syncToStatic);
            }
            else
            {
                for (var i = 0; i < targetChunks.Length; i++)
                {
                    var single = new NativeArray<int3>(1, Allocator.Temp);
                    try
                    {
                        single[0] = targetChunks[i];
                        var cMinV = targetChunks[i] * VoxelGridCoord.ChunkSize;
                        var cMaxV = cMinV + new int3(VoxelGridCoord.ChunkSize - 1);
                        RebuildRegionDerived(cMinV, cMaxV, new int3(VoxelGridCoord.ChunkSize), single, syncToStatic);
                    }
                    finally
                    {
                        single.Dispose();
                    }
                }
            }
        }

        private void RebuildRegionDerived(
            int3 minV,
            int3 maxV,
            int3 size,
            NativeArray<int3> targetChunks,
            bool syncToStatic
        )
        {
            var pad = 1;
            var pMin = minV - new int3(pad);
            var pSize = size + new int3(pad * 2);
            var total = pSize.x * pSize.y * pSize.z;

            var dist = new NativeArray<byte>(total, Allocator.Temp);
            try
            {
                var strideY = pSize.x;
                var strideZ = pSize.x * pSize.y;

                // Pass 0: seed distances from current dynamic occupancy
                for (var z = 0; z < pSize.z; z++)
                {
                    for (var y = 0; y < pSize.y; y++)
                    {
                        var rowIdx = z * strideZ + y * strideY;
                        for (var x = 0; x < pSize.x; x++)
                        {
                            var worldV = pMin + new int3(x, y, z);
                            if (!IsVoxelInBounds(worldV))
                            {
                                dist[rowIdx + x] = VoxelCell.MaxClearance;
                                continue;
                            }

                            var cell = GetDynamicCell(worldV);
                            if (cell.IsSolid)
                            {
                                dist[rowIdx + x] = 0;
                            }
                            else
                            {
                                var isBorder =
                                    x == 0
                                    || y == 0
                                    || z == 0
                                    || x == pSize.x - 1
                                    || y == pSize.y - 1
                                    || z == pSize.z - 1;
                                dist[rowIdx + x] = isBorder ? cell.Clearance : VoxelCell.MaxClearance;
                            }
                        }
                    }
                }

                // Pass 1: Forward Chamfer (L1 / 6-neighbor distance)
                for (var z = 1; z < pSize.z - 1; z++)
                {
                    for (var y = 1; y < pSize.y - 1; y++)
                    {
                        var rowIdx = z * strideZ + y * strideY;
                        for (var x = 1; x < pSize.x - 1; x++)
                        {
                            var idx = rowIdx + x;
                            var d = (int)dist[idx];
                            if (d == 0)
                            {
                                continue;
                            }

                            var n1 = dist[idx - 1] + 1;
                            var n2 = dist[idx - strideY] + 1;
                            var n3 = dist[idx - strideZ] + 1;
                            d = math.min(d, math.min(n1, math.min(n2, n3)));
                            dist[idx] = (byte)math.min(d, VoxelCell.MaxClearance);
                        }
                    }
                }

                // Pass 2: Backward Chamfer
                for (var z = pSize.z - 2; z >= 1; z--)
                {
                    for (var y = pSize.y - 2; y >= 1; y--)
                    {
                        var rowIdx = z * strideZ + y * strideY;
                        for (var x = pSize.x - 2; x >= 1; x--)
                        {
                            var idx = rowIdx + x;
                            var d = (int)dist[idx];
                            if (d == 0)
                            {
                                continue;
                            }

                            var n1 = dist[idx + 1] + 1;
                            var n2 = dist[idx + strideY] + 1;
                            var n3 = dist[idx + strideZ] + 1;
                            d = math.min(d, math.min(n1, math.min(n2, n3)));
                            dist[idx] = (byte)math.min(d, VoxelCell.MaxClearance);
                        }
                    }
                }

                // Write back derived SurfaceMask, QuantizedNormal, Clearance and compress uniform chunks
                for (var ci = 0; ci < targetChunks.Length; ci++)
                {
                    var chunkCoord = targetChunks[ci];
                    if (!IsChunkInBounds(chunkCoord))
                    {
                        continue;
                    }

                    var cOrigin = chunkCoord * VoxelGridCoord.ChunkSize;
                    var allEmptyDefault = true;
                    var allSolidStatic = true;

                    for (var lz = 0; lz < VoxelGridCoord.ChunkSize; lz++)
                    {
                        for (var ly = 0; ly < VoxelGridCoord.ChunkSize; ly++)
                        {
                            for (var lx = 0; lx < VoxelGridCoord.ChunkSize; lx++)
                            {
                                var v = cOrigin + new int3(lx, ly, lz);
                                var px = v.x - pMin.x;
                                var py = v.y - pMin.y;
                                var pz = v.z - pMin.z;
                                var pIdx = pz * strideZ + py * strideY + px;
                                var d = dist[pIdx];
                                var existing = GetDynamicCell(v);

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
                                }
                                else
                                {
                                    allSolidStatic = false;
                                    var mask = ComputeInBoundsSurfaceMask(v, out _);

                                    if (
                                        mask != 0
                                        || d != VoxelCell.MaxClearance
                                        || existing.AreaId != 0
                                        || existing.Flags != 0
                                    )
                                    {
                                        allEmptyDefault = false;
                                    }
                                }
                            }
                        }
                    }

                    if (allEmptyDefault)
                    {
                        CompressChunk(chunkCoord, ChunkSlot.UniformAirIndex, syncToStatic);
                        continue;
                    }

                    if (allSolidStatic)
                    {
                        CompressChunk(chunkCoord, ChunkSlot.UniformSolidIndex, syncToStatic);
                        continue;
                    }

                    var dynIndex = EnsureDynamicAllocated(chunkCoord);
                    var dynBase = dynIndex * VoxelGridCoord.VoxelsPerChunk;
                    var slot = _chunkMap[chunkCoord];
                    var statBase =
                        syncToStatic && slot.StaticDataIndex >= 0
                            ? slot.StaticDataIndex * VoxelGridCoord.VoxelsPerChunk
                            : -1;

                    if (syncToStatic && statBase < 0)
                    {
                        slot = EnsureStaticAllocated(chunkCoord);
                        statBase = slot.StaticDataIndex * VoxelGridCoord.VoxelsPerChunk;
                    }

                    for (var lz = 0; lz < VoxelGridCoord.ChunkSize; lz++)
                    {
                        for (var ly = 0; ly < VoxelGridCoord.ChunkSize; ly++)
                        {
                            for (var lx = 0; lx < VoxelGridCoord.ChunkSize; lx++)
                            {
                                var v = cOrigin + new int3(lx, ly, lz);
                                var px = v.x - pMin.x;
                                var py = v.y - pMin.y;
                                var pz = v.z - pMin.z;
                                var pIdx = pz * strideZ + py * strideY + px;
                                var morton = Morton3D.Encode(lx, ly, lz);
                                var existing = _dynamicVoxels[dynBase + morton];

                                VoxelCell updated;
                                if (existing.IsSolid)
                                {
                                    updated = existing.WithDerived(0, existing.QuantizedNormal, 0);
                                }
                                else
                                {
                                    var mask = ComputeInBoundsSurfaceMask(v, out var normalSum);

                                    byte qNorm;
                                    if (mask == 0)
                                    {
                                        qNorm = 0;
                                    }
                                    else if (!syncToStatic || existing.QuantizedNormal == 0)
                                    {
                                        qNorm = VoxelMathUnity.EncodeNormal(
                                            math.normalizesafe(normalSum, new float3(0f, 1f, 0f))
                                        );
                                    }
                                    else
                                    {
                                        qNorm = existing.QuantizedNormal;
                                    }

                                    updated = existing.WithDerived(mask, qNorm, dist[pIdx]);
                                }

                                _dynamicVoxels[dynBase + morton] = updated;
                                if (statBase >= 0)
                                {
                                    _staticVoxels[statBase + morton] = updated;
                                }
                            }
                        }
                    }

                    slot = _chunkMap[chunkCoord];
                    slot.Version = NextVersion(slot.Version);
                    _chunkMap[chunkCoord] = slot;
                }
            }
            finally
            {
                dist.Dispose();
            }
        }

        public void CompactStorage(int extraDynamicChunkHeadroom = 16)
        {
            if (_staticVoxels.IsCreated && _staticVoxelLength > 0 && _staticVoxels.Length > _staticVoxelLength)
            {
                var compactedStatic = new NativeArray<VoxelCell>(
                    _staticVoxelLength,
                    Allocator.Persistent,
                    NativeArrayOptions.UninitializedMemory
                );
                NativeArray<VoxelCell>.Copy(_staticVoxels, compactedStatic, _staticVoxelLength);
                _staticVoxels.Dispose();
                _staticVoxels = compactedStatic;
            }

            if (_dynamicVoxels.IsCreated && _dynamicVoxelLength > 0)
            {
                var desiredDynCap =
                    _dynamicVoxelLength + math.max(0, extraDynamicChunkHeadroom) * VoxelGridCoord.VoxelsPerChunk;
                if (_dynamicVoxels.Length > desiredDynCap)
                {
                    var compactedDynamic = new NativeArray<VoxelCell>(
                        desiredDynCap,
                        Allocator.Persistent,
                        NativeArrayOptions.UninitializedMemory
                    );
                    NativeArray<VoxelCell>.Copy(_dynamicVoxels, compactedDynamic, _dynamicVoxelLength);
                    _dynamicVoxels.Dispose();
                    _dynamicVoxels = compactedDynamic;
                }
            }
        }

        public void IncrementWorldVersion() => WorldVersion++;

        public long EstimateNativeMemoryBytes()
        {
            long bytes = 0L;
            if (_chunkMap.IsCreated)
            {
                bytes += (long)_chunkMap.Capacity * 32L;
            }

            if (_staticVoxels.IsCreated)
            {
                bytes += (long)_staticVoxels.Length * 4L;
            }

            if (_dynamicVoxels.IsCreated)
            {
                bytes += (long)_dynamicVoxels.Length * 4L;
            }

            if (_burstChamferScratch.IsCreated)
            {
                bytes += _burstChamferScratch.Capacity;
            }

            if (_burstOutputCells.IsCreated)
            {
                bytes += (long)_burstOutputCells.Capacity * 4L;
            }

            return bytes;
        }

        // Stage 1 of the 2-stage destruction contract: overwrites dynamic occupancy immediately across all touched chunks in frame 0.
        public void ApplyOccupancyBoxImmediate(
            int3 minVoxel,
            int3 maxVoxelInclusive,
            VoxelOccupancy occupancy,
            byte areaId,
            NativeList<int3> touchedChunksOut,
            byte flags = 0
        )
        {
            var clampedMinChunk = math.max(MinChunk, VoxelMathUnity.VoxelToChunk(minVoxel));
            var clampedMaxChunk = math.min(MaxChunk, VoxelMathUnity.VoxelToChunk(maxVoxelInclusive));
            if (math.any(clampedMinChunk > clampedMaxChunk))
            {
                return;
            }

            _burstBoxWrites.Clear();
            for (var cz = clampedMinChunk.z; cz <= clampedMaxChunk.z; cz++)
            {
                for (var cy = clampedMinChunk.y; cy <= clampedMaxChunk.y; cy++)
                {
                    for (var cx = clampedMinChunk.x; cx <= clampedMaxChunk.x; cx++)
                    {
                        var coord = new int3(cx, cy, cz);
                        var chunkOrigin = coord * VoxelGridCoord.ChunkSize;
                        var localMin = math.clamp(
                            minVoxel - chunkOrigin,
                            int3.zero,
                            new int3(VoxelGridCoord.ChunkSize - 1)
                        );
                        var localMax = math.clamp(
                            maxVoxelInclusive - chunkOrigin,
                            int3.zero,
                            new int3(VoxelGridCoord.ChunkSize - 1)
                        );
                        var dynIdx = EnsureDynamicAllocated(coord);
                        _burstBoxWrites.Add(
                            new VoxelBoxChunkWrite
                            {
                                ChunkCoord = coord,
                                DynamicBase = dynIdx * VoxelGridCoord.VoxelsPerChunk,
                                LocalMin = localMin,
                                LocalMax = localMax,
                            }
                        );
                        touchedChunksOut.Add(coord);
                    }
                }
            }

            if (_burstBoxWrites.Length == 0)
            {
                return;
            }

            var job = new BurstVoxelOccupancyBoxWriteJob
            {
                Writes = _burstBoxWrites.AsArray(),
                Occupancy = (byte)occupancy,
                AreaId = areaId,
                Flags = flags,
                DynamicVoxels = _dynamicVoxels.GetSubArray(0, _dynamicVoxelLength),
            };
            job.Schedule(_burstBoxWrites.Length, 1).Complete();

            for (var i = 0; i < _burstBoxWrites.Length; i++)
            {
                BumpChunkVersionOnly(_burstBoxWrites[i].ChunkCoord);
            }

            WorldVersion++;
        }

        // Stage 2 of the 2-stage destruction contract: Burst L1 Chamfer + surface mask rebuild for budgeted chunk batches.
        public void RebuildDerivedChunksBurst(NativeArray<int3> targetChunks, bool syncToStatic)
        {
            var count = targetChunks.Length;
            if (count == 0)
            {
                return;
            }

            var neededDist = count * BurstVoxelChunkChamferJob.PaddedVolume;
            var neededOut = count * VoxelGridCoord.VoxelsPerChunk;
            if (_burstChamferScratch.Length < neededDist)
            {
                _burstChamferScratch.ResizeUninitialized(neededDist);
            }

            if (_burstOutputCells.Length < neededOut)
            {
                _burstOutputCells.ResizeUninitialized(neededOut);
            }

            if (_burstUniformFlags.Length < count)
            {
                _burstUniformFlags.ResizeUninitialized(count);
            }

            // Copy caller-supplied chunk coordinates into persistent scratch so Allocator.Temp inputs are job-safe
            _burstTargetChunks.ResizeUninitialized(count);
            NativeArray<int3>.Copy(targetChunks, _burstTargetChunks.AsArray(), count);

            var ro = AsReadOnly();
            var job = new BurstVoxelChunkChamferJob
            {
                Volume = ro,
                TargetChunks = _burstTargetChunks.AsArray(),
                SyncToStatic = (byte)(syncToStatic ? 1 : 0),
                ScratchDist = _burstChamferScratch.AsArray().GetSubArray(0, neededDist),
                OutputCells = _burstOutputCells.AsArray().GetSubArray(0, neededOut),
                UniformResults = _burstUniformFlags.AsArray().GetSubArray(0, count),
            };
            job.Schedule(count, 1).Complete();

            for (var i = 0; i < count; i++)
            {
                var coord = targetChunks[i];
                if (!IsChunkInBounds(coord))
                {
                    continue;
                }

                var uFlag = _burstUniformFlags[i];
                if (uFlag == BurstVoxelChunkChamferJob.UniformEmptyDefault)
                {
                    CompressChunk(coord, ChunkSlot.UniformAirIndex, syncToStatic);
                    continue;
                }

                if (uFlag == BurstVoxelChunkChamferJob.UniformSolidStatic)
                {
                    CompressChunk(coord, ChunkSlot.UniformSolidIndex, syncToStatic);
                    continue;
                }

                var dynIdx = EnsureDynamicAllocated(coord);
                var dynBase = dynIdx * VoxelGridCoord.VoxelsPerChunk;
                var srcBase = i * VoxelGridCoord.VoxelsPerChunk;
                NativeArray<VoxelCell>.Copy(
                    _burstOutputCells.AsArray(),
                    srcBase,
                    _dynamicVoxels,
                    dynBase,
                    VoxelGridCoord.VoxelsPerChunk
                );

                if (syncToStatic)
                {
                    var slotStat = EnsureStaticAllocated(coord);
                    var statBase = slotStat.StaticDataIndex * VoxelGridCoord.VoxelsPerChunk;
                    NativeArray<VoxelCell>.Copy(
                        _burstOutputCells.AsArray(),
                        srcBase,
                        _staticVoxels,
                        statBase,
                        VoxelGridCoord.VoxelsPerChunk
                    );
                }

                BumpChunkVersionOnly(coord);
            }

            WorldVersion++;
        }

        private byte ComputeInBoundsSurfaceMask(int3 v, out float3 normalSum)
        {
            byte mask = 0;
            normalSum = float3.zero;
            if (IsInBoundsSolid(v + new int3(1, 0, 0)))
            {
                mask |= VoxelCell.SurfacePosX;
                normalSum += new float3(-1f, 0f, 0f);
            }

            if (IsInBoundsSolid(v + new int3(-1, 0, 0)))
            {
                mask |= VoxelCell.SurfaceNegX;
                normalSum += new float3(1f, 0f, 0f);
            }

            if (IsInBoundsSolid(v + new int3(0, 1, 0)))
            {
                mask |= VoxelCell.SurfacePosY;
                normalSum += new float3(0f, -1f, 0f);
            }

            if (IsInBoundsSolid(v + new int3(0, -1, 0)))
            {
                mask |= VoxelCell.SurfaceNegY;
                normalSum += new float3(0f, 1f, 0f);
            }

            if (IsInBoundsSolid(v + new int3(0, 0, 1)))
            {
                mask |= VoxelCell.SurfacePosZ;
                normalSum += new float3(0f, 0f, -1f);
            }

            if (IsInBoundsSolid(v + new int3(0, 0, -1)))
            {
                mask |= VoxelCell.SurfaceNegZ;
                normalSum += new float3(0f, 0f, 1f);
            }

            return mask;
        }

        private bool IsInBoundsSolid(int3 v) => IsVoxelInBounds(v) && GetDynamicCell(v).IsSolid;

        public uint GetChunkVersion(int3 chunkCoord) =>
            _chunkMap.TryGetValue(chunkCoord, out var slot) ? slot.Version : 0u;

        private void CompressChunk(int3 chunkCoord, int uniformIndex, bool syncToStatic)
        {
            if (!_chunkMap.TryGetValue(chunkCoord, out var slot))
            {
                AddChunkSlot(
                    chunkCoord,
                    new ChunkSlot
                    {
                        StaticDataIndex = uniformIndex,
                        DynamicDataIndex = uniformIndex,
                        Version = 1u,
                    }
                );
                return;
            }

            if (slot.DynamicDataIndex >= 0)
            {
                _freeDynamicSlots.Add(slot.DynamicDataIndex);
            }

            slot.DynamicDataIndex = uniformIndex;
            if (syncToStatic)
            {
                slot.StaticDataIndex = uniformIndex;
            }

            slot.Version = NextVersion(slot.Version);
            _chunkMap[chunkCoord] = slot;
        }

        private ChunkSlot EnsureStaticAllocated(int3 chunkCoord)
        {
            if (!_chunkMap.TryGetValue(chunkCoord, out var slot))
            {
                var statIdx = AllocateStaticSlot();
                FillRange(_staticVoxels, statIdx, VoxelCell.EmptyAir);
                slot = new ChunkSlot
                {
                    StaticDataIndex = statIdx,
                    DynamicDataIndex = ChunkSlot.UniformAirIndex,
                    Version = 1u,
                };
                AddChunkSlot(chunkCoord, slot);
                return slot;
            }

            if (slot.StaticDataIndex >= 0)
            {
                return slot;
            }

            var newStatIdx = AllocateStaticSlot();
            var fill =
                slot.StaticDataIndex == ChunkSlot.UniformSolidIndex ? VoxelCell.SolidStaticCell : VoxelCell.EmptyAir;
            FillRange(_staticVoxels, newStatIdx, fill);
            slot.StaticDataIndex = newStatIdx;
            _chunkMap[chunkCoord] = slot;
            return slot;
        }

        private int AllocateStaticSlot()
        {
            var slotIndex = _staticVoxelLength / VoxelGridCoord.VoxelsPerChunk;
            var newLen = _staticVoxelLength + VoxelGridCoord.VoxelsPerChunk;
            if (newLen > _staticVoxels.Length)
            {
                GrowExactVoxelArray(ref _staticVoxels, _staticVoxelLength, newLen);
            }

            _staticVoxelLength = newLen;
            return slotIndex;
        }

        private int AllocateDynamicSlot()
        {
            if (_freeDynamicSlots.Length > 0)
            {
                var last = _freeDynamicSlots.Length - 1;
                var reused = _freeDynamicSlots[last];
                _freeDynamicSlots.RemoveAt(last);
                return reused;
            }

            var slotIndex = _dynamicVoxelLength / VoxelGridCoord.VoxelsPerChunk;
            var newLen = _dynamicVoxelLength + VoxelGridCoord.VoxelsPerChunk;
            if (newLen > _dynamicVoxels.Length)
            {
                GrowExactVoxelArray(ref _dynamicVoxels, _dynamicVoxelLength, newLen);
            }

            _dynamicVoxelLength = newLen;
            return slotIndex;
        }

        private static void GrowExactVoxelArray(ref NativeArray<VoxelCell> buffer, int validLen, int minNeededLen)
        {
            var neededChunks = (minNeededLen + VoxelGridCoord.VoxelsPerChunk - 1) / VoxelGridCoord.VoxelsPerChunk;
            var curChunks = buffer.IsCreated ? buffer.Length / VoxelGridCoord.VoxelsPerChunk : 0;
            // Grow linearly in 64-chunk (1 MiB) increments instead of power-of-2 doubling to keep Tier 3 memory deterministic
            var nextChunks = math.max(neededChunks, curChunks + ChunkGrowthStep);
            var nextArr = new NativeArray<VoxelCell>(
                nextChunks * VoxelGridCoord.VoxelsPerChunk,
                Allocator.Persistent,
                NativeArrayOptions.UninitializedMemory
            );
            if (buffer.IsCreated)
            {
                if (validLen > 0)
                {
                    NativeArray<VoxelCell>.Copy(buffer, nextArr, validLen);
                }

                buffer.Dispose();
            }

            buffer = nextArr;
        }

        private static void FillRange(NativeArray<VoxelCell> buffer, int slotIndex, VoxelCell value)
        {
            var start = slotIndex * VoxelGridCoord.VoxelsPerChunk;
            for (var i = 0; i < VoxelGridCoord.VoxelsPerChunk; i++)
            {
                buffer[start + i] = value;
            }
        }

        public void BumpChunkVersionOnly(int3 chunkCoord)
        {
            if (!_chunkMap.TryGetValue(chunkCoord, out var slot))
            {
                return;
            }

            slot.Version = NextVersion(slot.Version);
            _chunkMap[chunkCoord] = slot;
        }

        private void AddChunkSlot(int3 chunkCoord, ChunkSlot slot)
        {
            if (_chunkMap.Count() + 1 >= (int)(_chunkMap.Capacity * 0.75f))
            {
                _chunkMap.Capacity = math.max(16, _chunkMap.Capacity * 2);
            }

            _chunkMap.Add(chunkCoord, slot);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint NextVersion(uint version)
        {
            var next = version + 1u;
            return next == 0u ? 1u : next;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_chunkMap.IsCreated)
            {
                _chunkMap.Dispose();
            }

            if (_staticVoxels.IsCreated)
            {
                _staticVoxels.Dispose();
            }

            if (_dynamicVoxels.IsCreated)
            {
                _dynamicVoxels.Dispose();
            }

            if (_freeDynamicSlots.IsCreated)
            {
                _freeDynamicSlots.Dispose();
            }

            if (_burstChamferScratch.IsCreated)
            {
                _burstChamferScratch.Dispose();
            }

            if (_burstOutputCells.IsCreated)
            {
                _burstOutputCells.Dispose();
            }

            if (_burstUniformFlags.IsCreated)
            {
                _burstUniformFlags.Dispose();
            }

            if (_burstBoxWrites.IsCreated)
            {
                _burstBoxWrites.Dispose();
            }

            if (_burstTargetChunks.IsCreated)
            {
                _burstTargetChunks.Dispose();
            }
        }
    }
}
