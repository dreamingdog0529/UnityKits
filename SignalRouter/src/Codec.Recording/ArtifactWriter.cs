using System;
using System.Collections.Generic;
using SignalRouter.Codec.Shared;
using SignalRouter.Contracts;

namespace SignalRouter.Codec.Recording
{
    public sealed class ArtifactWriter : IDisposable
    {
        private readonly IArtifactStorage _storage;
        private readonly HashSet<ContentId> _writtenBlobs = new HashSet<ContentId>();
        private bool _headerWritten;

        public ArtifactWriter(IArtifactStorage storage)
        {
            this._storage = storage ?? throw new ArgumentNullException(nameof(storage));
        }

        public long WrittenBytes => _storage.WrittenBytes;

        public bool ContainsBlob(ContentId id) => _writtenBlobs.Contains(id);

        public WriteAnswer WriteHeader(string artifactId, RuntimeIncarnationId incarnation)
        {
            if (_headerWritten)
            {
                throw new InvalidOperationException("The header is written exactly once.");
            }

            ContractGrammar.ValidateIdentifier(artifactId, nameof(artifactId));
            if (incarnation.IsDefault)
            {
                throw new ArgumentException(
                    "The header requires a non-default incarnation.",
                    nameof(incarnation)
                );
            }

            var writer = PayloadWriter.Rent();
            try
            {
                writer.WriteMagic(0x53, 0x52, 0x52, 0x45); // "SRRE"
                writer.WriteVaruint(RecordingSchema.MajorVersion);
                writer.WriteVaruint(RecordingSchema.MinorVersion);
                writer.WriteString(artifactId);
                writer.WriteString(incarnation.Value);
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

        public WriteAnswer AppendBlob(ContentId id, ReadOnlySpan<byte> canonicalPayload) =>
            AppendBlob(id, canonicalPayload, long.MaxValue);

        public WriteAnswer AppendBlob(
            ContentId id,
            ReadOnlySpan<byte> canonicalPayload,
            long totalByteBudget
        )
        {
            if (id.IsDefault)
            {
                throw new ArgumentException("A blob requires a non-default ContentId.", nameof(id));
            }

            if (_writtenBlobs.Contains(id))
            {
                return WriteAnswer.Committed;
            }

            var writer = PayloadWriter.Rent();
            try
            {
                RecordingPayloadCodec.WriteContentId(ref writer, id);
                writer.WriteVaruint(canonicalPayload.Length);
                foreach (var value in canonicalPayload)
                {
                    writer.WriteRaw(value);
                }

                var answer = AppendRecord(RecordKind.Blob, writer.WrittenSpan, totalByteBudget);
                if (answer == WriteAnswer.Committed)
                {
                    _writtenBlobs.Add(id);
                }

                return answer;
            }
            finally
            {
                writer.Dispose();
            }
        }

        public WriteAnswer AppendBlobOrDelta(
            ContentId id,
            ReadOnlySpan<byte> canonicalPayload,
            ContentId baseId,
            ReadOnlySpan<byte> basePayload,
            long totalByteBudget,
            out bool wroteDelta
        )
        {
            wroteDelta = false;
            if (id.IsDefault)
            {
                throw new ArgumentException("A blob requires a non-default ContentId.", nameof(id));
            }

            if (!_writtenBlobs.Contains(baseId))
            {
                throw new InvalidOperationException(
                    "The delta base must already be in this artifact."
                );
            }

            if (_writtenBlobs.Contains(id))
            {
                return WriteAnswer.Committed;
            }

            var prefix = CommonPrefix(basePayload, canonicalPayload);
            var suffix = CommonSuffix(basePayload, canonicalPayload, prefix);
            var insert = canonicalPayload.Length - prefix - suffix;

            var delta = PayloadWriter.Rent();
            try
            {
                RecordingPayloadCodec.WriteContentId(ref delta, id);
                var idEncodedSize = delta.WrittenSpan.Length;
                RecordingPayloadCodec.WriteContentId(ref delta, baseId);
                delta.WriteVaruint(canonicalPayload.Length);
                delta.WriteVaruint(prefix);
                delta.WriteVaruint(suffix);
                delta.WriteVaruint(insert);
                for (var i = 0; i < insert; i++)
                {
                    delta.WriteRaw(canonicalPayload[prefix + i]);
                }

                var fullPayloadSize =
                    idEncodedSize + VaruintSize(canonicalPayload.Length) + canonicalPayload.Length;
                if (delta.WrittenSpan.Length < fullPayloadSize)
                {
                    var answer = AppendRecord(
                        RecordKind.DeltaBlob,
                        delta.WrittenSpan,
                        totalByteBudget
                    );
                    if (answer == WriteAnswer.Committed)
                    {
                        _writtenBlobs.Add(id);
                        wroteDelta = true;
                    }

                    return answer;
                }
            }
            finally
            {
                delta.Dispose();
            }

            return AppendBlob(id, canonicalPayload, totalByteBudget);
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

        private static int CommonSuffix(
            ReadOnlySpan<byte> baseBytes,
            ReadOnlySpan<byte> result,
            int prefix
        )
        {
            var bound = Math.Min(baseBytes.Length, result.Length) - prefix;
            var length = 0;
            while (
                length < bound
                && baseBytes[baseBytes.Length - 1 - length] == result[result.Length - 1 - length]
            )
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

        public WriteAnswer AppendCut(EvidenceCut cut) => AppendCut(cut, long.MaxValue);

        public WriteAnswer AppendCut(EvidenceCut cut, long totalByteBudget)
        {
            if (cut == null)
            {
                throw new ArgumentNullException(nameof(cut));
            }

            var writer = PayloadWriter.Rent();
            try
            {
                RecordingPayloadCodec.WriteCut(ref writer, cut);
                return AppendRecord(RecordKind.EvidenceCut, writer.WrittenSpan, totalByteBudget);
            }
            finally
            {
                writer.Dispose();
            }
        }

        private WriteAnswer AppendRecord(
            RecordKind kind,
            ReadOnlySpan<byte> payload,
            long totalByteBudget = long.MaxValue
        )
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
                foreach (var value in payload)
                {
                    framing.WriteRaw(value);
                }

                // チェックサムが対象にするのは kind ‖ length ‖ payload、つまりここまでに
                // フレーム化したすべてです。そのあとにコミットバイトが続きます（ADR 0016）。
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
