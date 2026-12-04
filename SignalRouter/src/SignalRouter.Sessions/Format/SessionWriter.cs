using System;
using System.Collections.Generic;
using UnityKits.SignalRouter.Codec.Shared;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.Sessions
{
    public sealed class SessionWriter : IDisposable
    {
        private readonly ISessionStorage _storage;
        private readonly HashSet<Digest> _writtenBlobs = new HashSet<Digest>();
        private bool _headerWritten;

        public SessionWriter(ISessionStorage storage)
        {
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        }

        public long WrittenBytes => _storage.WrittenBytes;

        public bool ContainsBlob(Digest digest) => _writtenBlobs.Contains(digest);

        public WriteAnswer WriteHeader(string sessionId, string instanceId)
        {
            if (_headerWritten)
            {
                throw new InvalidOperationException("The header is written exactly once.");
            }

            ContractGrammar.ValidateIdentifier(sessionId, nameof(sessionId));
            ContractGrammar.ValidateIdentifier(instanceId, nameof(instanceId));

            var writer = PayloadWriter.Rent();
            try
            {
                writer.WriteMagic(0x53, 0x52, 0x52, 0x45);
                writer.WriteVaruint(RecordingSchema.MajorVersion);
                writer.WriteVaruint(RecordingSchema.MinorVersion);
                writer.WriteString(sessionId);
                writer.WriteString(instanceId);
                var answer = _storage.Append(writer.WrittenSpan);
                _headerWritten = answer == WriteAnswer.Committed;
                return answer;
            }
            finally
            {
                writer.Dispose();
            }
        }

        public WriteAnswer AppendProfile(ReplayComparisonProfile profile)
        {
            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }

            var writer = PayloadWriter.Rent();
            try
            {
                RecordingPayloadCodec.WriteProfile(ref writer, profile);
                return AppendRecord(RecordKind.ComparisonProfile, writer.WrittenSpan);
            }
            finally
            {
                writer.Dispose();
            }
        }

        public WriteAnswer AppendBlob(Digest digest, ReadOnlySpan<byte> canonicalPayload) => AppendBlob(digest, canonicalPayload, long.MaxValue);

        public WriteAnswer AppendBlob(Digest digest, ReadOnlySpan<byte> canonicalPayload, long totalByteBudget)
        {
            if (digest.IsDefault)
            {
                throw new ArgumentException("A blob requires a non-default Digest.", nameof(digest));
            }

            if (_writtenBlobs.Contains(digest))
            {
                return WriteAnswer.Committed;
            }

            var writer = PayloadWriter.Rent();
            try
            {
                RecordingPayloadCodec.WriteDigest(ref writer, digest);
                writer.WriteVaruint(canonicalPayload.Length);
                writer.WriteBytes(canonicalPayload);

                var answer = AppendRecord(RecordKind.Blob, writer.WrittenSpan, totalByteBudget);
                if (answer == WriteAnswer.Committed)
                {
                    _writtenBlobs.Add(digest);
                }

                return answer;
            }
            finally
            {
                writer.Dispose();
            }
        }

        public WriteAnswer AppendBlobOrDelta(Digest digest, ReadOnlySpan<byte> canonicalPayload, Digest baseDigest, ReadOnlySpan<byte> basePayload, long totalByteBudget, out bool wroteDelta)
        {
            wroteDelta = false;
            if (digest.IsDefault)
            {
                throw new ArgumentException("A blob requires a non-default Digest.", nameof(digest));
            }

            if (!_writtenBlobs.Contains(baseDigest))
            {
                throw new InvalidOperationException("The delta base must already be in this session.");
            }

            if (_writtenBlobs.Contains(digest))
            {
                return WriteAnswer.Committed;
            }

            var prefix = CommonPrefix(basePayload, canonicalPayload);
            var suffix = CommonSuffix(basePayload, canonicalPayload, prefix);
            var insert = canonicalPayload.Length - prefix - suffix;

            var delta = PayloadWriter.Rent();
            try
            {
                RecordingPayloadCodec.WriteDigest(ref delta, digest);
                var idEncodedSize = delta.WrittenSpan.Length;
                RecordingPayloadCodec.WriteDigest(ref delta, baseDigest);
                delta.WriteVaruint(canonicalPayload.Length);
                delta.WriteVaruint(prefix);
                delta.WriteVaruint(suffix);
                delta.WriteVaruint(insert);
                delta.WriteBytes(canonicalPayload.Slice(prefix, insert));

                var fullPayloadSize = idEncodedSize + VaruintSize(canonicalPayload.Length) + canonicalPayload.Length;
                if (delta.WrittenSpan.Length < fullPayloadSize)
                {
                    var answer = AppendRecord(RecordKind.DeltaBlob, delta.WrittenSpan, totalByteBudget);
                    if (answer == WriteAnswer.Committed)
                    {
                        _writtenBlobs.Add(digest);
                        wroteDelta = true;
                    }

                    return answer;
                }
            }
            finally
            {
                delta.Dispose();
            }

            return AppendBlob(digest, canonicalPayload, totalByteBudget);
        }

        public WriteAnswer AppendTimeline(TimelineRecord entry, long totalByteBudget)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            var writer = PayloadWriter.Rent();
            try
            {
                RecordingPayloadCodec.WriteTimeline(ref writer, entry);
                return AppendRecord(RecordKind.Timeline, writer.WrittenSpan, totalByteBudget);
            }
            finally
            {
                writer.Dispose();
            }
        }

        public WriteAnswer AppendCheckpoint(EvidenceCheckpoint checkpoint) => AppendCheckpoint(checkpoint, long.MaxValue);

        public WriteAnswer AppendCheckpoint(EvidenceCheckpoint checkpoint, long totalByteBudget)
        {
            if (checkpoint == null)
            {
                throw new ArgumentNullException(nameof(checkpoint));
            }

            var writer = PayloadWriter.Rent();
            try
            {
                RecordingPayloadCodec.WriteCheckpoint(ref writer, checkpoint);
                return AppendRecord(RecordKind.EvidenceCheckpoint, writer.WrittenSpan, totalByteBudget);
            }
            finally
            {
                writer.Dispose();
            }
        }

        private static int CommonPrefix(ReadOnlySpan<byte> baseBytes, ReadOnlySpan<byte> result)
        {
            var bound = Math.Min(baseBytes.Length, result.Length);
            var length = 0;
            while (length < bound && baseBytes[length] == result[length])
            {
                length++;
            }

            return length;
        }

        private static int CommonSuffix(ReadOnlySpan<byte> baseBytes, ReadOnlySpan<byte> result, int prefix)
        {
            var bound = Math.Min(baseBytes.Length, result.Length) - prefix;
            var length = 0;
            while (length < bound && baseBytes[baseBytes.Length - 1 - length] == result[result.Length - 1 - length])
            {
                length++;
            }

            return length;
        }

        private static int VaruintSize(int value)
        {
            var size = 1;
            var remaining = (uint)value;
            while (remaining >= 0x80)
            {
                remaining >>= 7;
                size++;
            }

            return size;
        }

        private WriteAnswer AppendRecord(RecordKind kind, ReadOnlySpan<byte> payload, long totalByteBudget = long.MaxValue)
        {
            if (!_headerWritten)
            {
                throw new InvalidOperationException("The header precedes every record.");
            }

            var framing = PayloadWriter.Rent();
            try
            {
                framing.WriteRaw((byte)kind);
                framing.WriteVaruint(payload.Length);
                framing.WriteBytes(payload);

                var crc = Crc32C.Compute(framing.WrittenSpan);
                framing.WriteRaw((byte)(crc >> 24));
                framing.WriteRaw((byte)(crc >> 16));
                framing.WriteRaw((byte)(crc >> 8));
                framing.WriteRaw((byte)crc);
                framing.WriteRaw(RecordingSchema.CommitByte);
                if (_storage.WrittenBytes + framing.WrittenSpan.Length > totalByteBudget)
                {
                    return WriteAnswer.OverBudget;
                }

                return _storage.Append(framing.WrittenSpan);
            }
            finally
            {
                framing.Dispose();
            }
        }

        public void Dispose() => _storage.Dispose();
    }
}
