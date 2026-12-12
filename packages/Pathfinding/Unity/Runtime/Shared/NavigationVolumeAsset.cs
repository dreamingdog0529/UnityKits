using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding
{
    [CreateAssetMenu(fileName = "NavigationVolume", menuName = "UnityKits/Pathfinding/Navigation Volume Asset")]
    public sealed class NavigationVolumeAsset : ScriptableObject
    {
        public const int CurrentFormatVersion = NavigationVolumeSnapshot.CurrentFormatVersion;

        [SerializeField]
        private int _formatVersion = CurrentFormatVersion;

        [SerializeField]
        private float _voxelSize = 0.5f;

        [SerializeField]
        private Vector3 _origin;

        [SerializeField]
        private Vector3Int _minChunk;

        [SerializeField]
        private Vector3Int _maxChunk;

        [SerializeField]
        private Vector3 _logicalSizeMeters;

        [SerializeField]
        [HideInInspector]
        private byte[] _compressedData = Array.Empty<byte>();

        public int FormatVersion => _formatVersion;
        public float VoxelSize => _voxelSize;
        public float3 Origin => _origin;
        public int3 MinChunk => new(_minChunk.x, _minChunk.y, _minChunk.z);
        public int3 MaxChunk => new(_maxChunk.x, _maxChunk.y, _maxChunk.z);
        public float3 LogicalSizeMeters => _logicalSizeMeters;
        public bool HasExplicitLogicalSize =>
            _logicalSizeMeters.x > 0f && _logicalSizeMeters.y > 0f && _logicalSizeMeters.z > 0f;
        public bool HasBakedData => _compressedData != null && _compressedData.Length > 0;
        public int CompressedByteLength => _compressedData?.Length ?? 0;

        public Bounds WorldBounds
        {
            get
            {
                var min = Origin + (float3)(MinChunk * VoxelGridCoord.ChunkSize) * VoxelSize;
                var max = Origin + (float3)((MaxChunk + new int3(1)) * VoxelGridCoord.ChunkSize) * VoxelSize;
                var center = (min + max) * 0.5f;
                var size = max - min;
                return new Bounds(center, size);
            }
        }

        public NavigationVolumeSnapshot ToSnapshot()
        {
            var chunks = NavigationVolumeCodec.DecompressChunks(_compressedData);
            return new NavigationVolumeSnapshot(
                _voxelSize,
                Origin.ToNavVec3(),
                MinChunk.ToNavInt3(),
                MaxChunk.ToNavInt3(),
                chunks,
                _formatVersion
            );
        }

        internal void SaveFrom(VoxelVolumeData volume)
        {
            _formatVersion = CurrentFormatVersion;
            _voxelSize = volume.VoxelSize;
            _origin = volume.Origin;
            _minChunk = new Vector3Int(volume.MinChunk.x, volume.MinChunk.y, volume.MinChunk.z);
            _maxChunk = new Vector3Int(volume.MaxChunk.x, volume.MaxChunk.y, volume.MaxChunk.z);
            _logicalSizeMeters = volume.HasExplicitLogicalSize
                ? (Vector3)volume.LogicalSizeMeters
                : (Vector3)volume.StoredSizeMeters;

            var keys = volume.ChunkMap.GetKeyArray(Allocator.Temp);
            try
            {
                var chunks = new List<NavigationVolumeChunkData>(keys.Length);
                for (var i = 0; i < keys.Length; i++)
                {
                    var coord = keys[i];
                    var slot = volume.ChunkMap[coord];
                    if (slot.StaticDataIndex == ChunkSlot.UniformAirIndex)
                    {
                        chunks.Add(
                            new NavigationVolumeChunkData(coord.ToNavInt3(), NavigationVolumeChunkKind.UniformAir)
                        );
                    }
                    else if (slot.StaticDataIndex == ChunkSlot.UniformSolidIndex)
                    {
                        chunks.Add(
                            new NavigationVolumeChunkData(coord.ToNavInt3(), NavigationVolumeChunkKind.UniformSolid)
                        );
                    }
                    else
                    {
                        var raw = new uint[VoxelGridCoord.VoxelsPerChunk];
                        var baseIdx = slot.StaticDataIndex * VoxelGridCoord.VoxelsPerChunk;
                        for (var m = 0; m < VoxelGridCoord.VoxelsPerChunk; m++)
                        {
                            raw[m] = volume.StaticVoxels[baseIdx + m].Raw;
                        }

                        chunks.Add(
                            new NavigationVolumeChunkData(coord.ToNavInt3(), NavigationVolumeChunkKind.DenseVoxels, raw)
                        );
                    }
                }

                _compressedData = NavigationVolumeCodec.CompressChunks(chunks);
            }
            finally
            {
                keys.Dispose();
            }
        }

        internal VoxelVolumeData CreateRuntimeVolume()
        {
            float3? explicitLogical = HasExplicitLogicalSize ? LogicalSizeMeters : (float3?)null;
            var volume = new VoxelVolumeData(math.max(0.05f, _voxelSize), Origin, MinChunk, MaxChunk, explicitLogical);
            if (!HasBakedData)
            {
                return volume;
            }

            var chunks = NavigationVolumeCodec.DecompressChunks(_compressedData);
            var denseCount = 0;
            for (var i = 0; i < chunks.Count; i++)
            {
                if (chunks[i].Kind == NavigationVolumeChunkKind.DenseVoxels && chunks[i].RawVoxels is not null)
                {
                    denseCount++;
                }
            }

            volume.PreallocateDenseChunkCapacity(denseCount);
            for (var i = 0; i < chunks.Count; i++)
            {
                var chunk = chunks[i];
                var coord = chunk.Coord.ToInt3();
                if (chunk.Kind == NavigationVolumeChunkKind.UniformAir)
                {
                    volume.ChunkMap[coord] = new ChunkSlot
                    {
                        StaticDataIndex = ChunkSlot.UniformAirIndex,
                        DynamicDataIndex = ChunkSlot.UniformAirIndex,
                        Version = 1u,
                    };
                }
                else if (chunk.Kind == NavigationVolumeChunkKind.UniformSolid)
                {
                    volume.ChunkMap[coord] = new ChunkSlot
                    {
                        StaticDataIndex = ChunkSlot.UniformSolidIndex,
                        DynamicDataIndex = ChunkSlot.UniformSolidIndex,
                        Version = 1u,
                    };
                }
                else if (chunk.RawVoxels is not null)
                {
                    var staticSlotIdx = volume.AllocateStaticChunkSlotRaw();
                    var dynSlotIdx = volume.AllocateDynamicChunkSlotRaw();

                    var statBase = staticSlotIdx * VoxelGridCoord.VoxelsPerChunk;
                    var dynBase = dynSlotIdx * VoxelGridCoord.VoxelsPerChunk;
                    for (var m = 0; m < VoxelGridCoord.VoxelsPerChunk; m++)
                    {
                        var cell = new VoxelCell(chunk.RawVoxels[m]);
                        volume.StaticVoxels[statBase + m] = cell;
                        volume.DynamicVoxels[dynBase + m] = cell;
                    }

                    volume.ChunkMap[coord] = new ChunkSlot
                    {
                        StaticDataIndex = staticSlotIdx,
                        DynamicDataIndex = dynSlotIdx,
                        Version = 1u,
                    };
                }
            }

            volume.CompactStorage();
            return volume;
        }
    }
}
