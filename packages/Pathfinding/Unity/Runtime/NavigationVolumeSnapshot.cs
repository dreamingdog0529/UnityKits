using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding
{
    public enum NavigationVolumeChunkKind : byte
    {
        UniformAir = 0,
        UniformSolid = 1,
        DenseVoxels = 2,
    }

    public sealed class NavigationVolumeChunkData
    {
        public NavInt3 Coord { get; }
        public NavigationVolumeChunkKind Kind { get; }
        public uint[]? RawVoxels { get; }

        public NavigationVolumeChunkData(NavInt3 coord, NavigationVolumeChunkKind kind, uint[]? rawVoxels = null)
        {
            if (kind == NavigationVolumeChunkKind.DenseVoxels)
            {
                if (rawVoxels is null || rawVoxels.Length != VoxelGridCoord.VoxelsPerChunk)
                {
                    throw new ArgumentException(
                        $"Dense chunk must have exactly {VoxelGridCoord.VoxelsPerChunk} voxels.",
                        nameof(rawVoxels)
                    );
                }
            }

            Coord = coord;
            Kind = kind;
            RawVoxels = rawVoxels;
        }
    }

    public sealed class NavigationVolumeSnapshot
    {
        public const int CurrentFormatVersion = 1;

        public int FormatVersion { get; }
        public float VoxelSize { get; }
        public NavVec3 Origin { get; }
        public NavInt3 MinChunk { get; }
        public NavInt3 MaxChunk { get; }
        public IReadOnlyList<NavigationVolumeChunkData> Chunks { get; }

        public NavigationVolumeSnapshot(
            float voxelSize,
            NavVec3 origin,
            NavInt3 minChunk,
            NavInt3 maxChunk,
            IReadOnlyList<NavigationVolumeChunkData> chunks,
            int formatVersion = CurrentFormatVersion
        )
        {
            FormatVersion = formatVersion;
            VoxelSize = float.IsFinite(voxelSize) ? MathF.Max(0.05f, voxelSize) : 0.5f;
            Origin = origin;
            MinChunk = minChunk;
            MaxChunk = maxChunk;
            Chunks = chunks ?? throw new ArgumentNullException(nameof(chunks));
        }

        public NavBounds WorldBounds
        {
            get
            {
                var min = new NavVec3(
                    Origin.X + MinChunk.X * VoxelGridCoord.ChunkSize * VoxelSize,
                    Origin.Y + MinChunk.Y * VoxelGridCoord.ChunkSize * VoxelSize,
                    Origin.Z + MinChunk.Z * VoxelGridCoord.ChunkSize * VoxelSize
                );
                var max = new NavVec3(
                    Origin.X + (MaxChunk.X + 1) * VoxelGridCoord.ChunkSize * VoxelSize,
                    Origin.Y + (MaxChunk.Y + 1) * VoxelGridCoord.ChunkSize * VoxelSize,
                    Origin.Z + (MaxChunk.Z + 1) * VoxelGridCoord.ChunkSize * VoxelSize
                );
                return NavBounds.FromMinMax(min, max);
            }
        }
    }

    public static class NavigationVolumeCodec
    {
        public const int MaxChunkCount = 65536;

        public static byte[] CompressChunks(IReadOnlyList<NavigationVolumeChunkData> chunks)
        {
            if (chunks is null)
            {
                throw new ArgumentNullException(nameof(chunks));
            }

            using var rawStream = new MemoryStream();
            using (var deflate = new DeflateStream(rawStream, CompressionLevel.Fastest, leaveOpen: true))
            using (var writer = new BinaryWriter(deflate))
            {
                writer.Write(chunks.Count);
                for (var i = 0; i < chunks.Count; i++)
                {
                    var chunk = chunks[i];
                    writer.Write(chunk.Coord.X);
                    writer.Write(chunk.Coord.Y);
                    writer.Write(chunk.Coord.Z);
                    writer.Write((byte)chunk.Kind);
                    if (chunk.Kind == NavigationVolumeChunkKind.DenseVoxels && chunk.RawVoxels is not null)
                    {
                        for (var m = 0; m < VoxelGridCoord.VoxelsPerChunk; m++)
                        {
                            writer.Write(chunk.RawVoxels[m]);
                        }
                    }
                }
            }

            return rawStream.ToArray();
        }

        public static IReadOnlyList<NavigationVolumeChunkData> DecompressChunks(byte[] compressedData)
        {
            if (compressedData is null || compressedData.Length == 0)
            {
                return Array.Empty<NavigationVolumeChunkData>();
            }

            using var memStream = new MemoryStream(compressedData, writable: false);
            using var deflate = new DeflateStream(memStream, CompressionMode.Decompress);
            using var reader = new BinaryReader(deflate);

            var chunkCount = reader.ReadInt32();
            if (chunkCount < 0 || chunkCount > MaxChunkCount)
            {
                throw new InvalidDataException($"Invalid chunk count: {chunkCount}.");
            }

            var chunks = new List<NavigationVolumeChunkData>(chunkCount);
            for (var i = 0; i < chunkCount; i++)
            {
                var coord = new NavInt3(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
                var rawKind = reader.ReadByte();
                var kind = (NavigationVolumeChunkKind)rawKind;
                switch (kind)
                {
                    case NavigationVolumeChunkKind.UniformAir:
                    case NavigationVolumeChunkKind.UniformSolid:
                        chunks.Add(new NavigationVolumeChunkData(coord, kind));
                        break;
                    case NavigationVolumeChunkKind.DenseVoxels:
                    {
                        var voxels = new uint[VoxelGridCoord.VoxelsPerChunk];
                        for (var m = 0; m < VoxelGridCoord.VoxelsPerChunk; m++)
                        {
                            voxels[m] = reader.ReadUInt32();
                        }

                        chunks.Add(new NavigationVolumeChunkData(coord, kind, voxels));
                        break;
                    }
                    default:
                        throw new InvalidDataException($"Unknown navigation volume chunk kind: {rawKind}.");
                }
            }

            return chunks;
        }
    }
}
