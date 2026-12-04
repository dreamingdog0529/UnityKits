using System;

namespace UnityKits.SignalRouter.Sessions
{
    internal enum RecordKind : byte
    {
        EvidenceCheckpoint = 0x01,
        Blob = 0x02,
        Timeline = 0x03,
        ComparisonProfile = 0x04,
        DeltaBlob = 0x05,
    }

    internal static class RecordingSchema
    {
        public const int MajorVersion = 2;

        public const int MinorVersion = 0;

        public const int MaxDeltaChainDepth = 32;

        public static ReadOnlySpan<byte> Magic => new byte[] { 0x53, 0x52, 0x52, 0x45 };

        public const byte CommitByte = 0xC7;
    }

    public sealed class SessionReadLimits
    {
        public const long DefaultMaxSessionBytes = 64L * 1024 * 1024;
        public const int DefaultMaxRecordCount = 131072;
        public const int DefaultMaxRecordBytes = 8 * 1024 * 1024;
        public const int DefaultMaxBlobBytes = 8 * 1024 * 1024;
        public const int DefaultMaxStringLength = 65536;

        public static SessionReadLimits Default { get; } = new SessionReadLimits(DefaultMaxSessionBytes, DefaultMaxRecordCount, DefaultMaxRecordBytes, DefaultMaxBlobBytes, DefaultMaxStringLength);

        public SessionReadLimits(long maxSessionBytes, int maxRecordCount, int maxRecordBytes, int maxBlobBytes, int maxStringLength, long maxTotalBlobBytes = 0)
        {
            if (maxSessionBytes < 1 || maxRecordCount < 1 || maxRecordBytes < 1 || maxBlobBytes < 1 || maxStringLength < 1 || maxTotalBlobBytes < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxSessionBytes), "Read limits must be positive.");
            }

            MaxSessionBytes = maxSessionBytes;
            MaxRecordCount = maxRecordCount;
            MaxRecordBytes = maxRecordBytes;
            MaxBlobBytes = maxBlobBytes;
            MaxStringLength = maxStringLength;
            var fanOut = RecordingSchema.MaxDeltaChainDepth + 1;
            MaxTotalBlobBytes =
                maxTotalBlobBytes > 0 ? maxTotalBlobBytes
                : maxSessionBytes > long.MaxValue / fanOut ? long.MaxValue
                : maxSessionBytes * fanOut;
        }

        public long MaxSessionBytes { get; }

        public int MaxRecordCount { get; }

        public int MaxRecordBytes { get; }

        public int MaxBlobBytes { get; }

        public int MaxStringLength { get; }

        public long MaxTotalBlobBytes { get; }
    }
}
