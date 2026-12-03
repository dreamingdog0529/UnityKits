using System;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions
{
    internal enum RecordKind : byte
    {
        EvidenceCut = 0x01,
        Blob = 0x02,

        Timeline = 0x03,

        ComparisonProfile = 0x04,

        DeltaBlob = 0x05,
    }

    internal static class RecordingSchema
    {
        public const int MajorVersion = 1;

        public const int MinorVersion = 1;

        public const int MaxDeltaChainDepth = 32;

        public static ReadOnlySpan<byte> Magic => new byte[] { 0x53, 0x52, 0x52, 0x45 };

        public const byte CommitByte = 0xC7;
    }

    public sealed class ArtifactReadLimits
    {
        public ArtifactReadLimits(long maxArtifactBytes, int maxRecordCount, int maxRecordBytes, int maxBlobBytes, int maxStringLength, long maxTotalBlobBytes = 0)
        {
            if (maxArtifactBytes < 1 || maxRecordCount < 1 || maxRecordBytes < 1 || maxBlobBytes < 1 || maxStringLength < 1 || maxTotalBlobBytes < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxArtifactBytes), "Read limits must be positive.");
            }

            MaxArtifactBytes = maxArtifactBytes;
            MaxRecordCount = maxRecordCount;
            MaxRecordBytes = maxRecordBytes;
            MaxBlobBytes = maxBlobBytes;
            MaxStringLength = maxStringLength;
            var fanOut = RecordingSchema.MaxDeltaChainDepth + 1;
            MaxTotalBlobBytes =
                maxTotalBlobBytes > 0 ? maxTotalBlobBytes
                : maxArtifactBytes > long.MaxValue / fanOut ? long.MaxValue
                : maxArtifactBytes * fanOut;
        }

        public long MaxArtifactBytes { get; }

        public int MaxRecordCount { get; }

        public int MaxRecordBytes { get; }

        public int MaxBlobBytes { get; }

        public int MaxStringLength { get; }

        public long MaxTotalBlobBytes { get; }
    }
}
