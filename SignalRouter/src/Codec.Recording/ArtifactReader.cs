using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using SignalRouter.Codec.Shared;
using SignalRouter.Contracts;

namespace SignalRouter.Codec.Recording
{
    public sealed class ArtifactReadResult
    {
        private readonly Dictionary<ContentId, byte[]> _blobs;

        internal ArtifactReadResult(
            int majorVersion,
            int minorVersion,
            string artifactId,
            RuntimeIncarnationId incarnation,
            ReplayComparisonProfile? profile,
            ValueArray<EvidenceCut> cuts,
            Dictionary<ContentId, byte[]> blobs,
            bool truncatedTail,
            bool integrityFailure,
            string? integrityDetail,
            ValueArray<TimelineRecord> timeline,
            int deltaBlobCount
        )
        {
            MajorVersion = majorVersion;
            MinorVersion = minorVersion;
            ArtifactId = artifactId;
            Incarnation = incarnation;
            Profile = profile;
            Cuts = cuts;
            this._blobs = blobs;
            TruncatedTail = truncatedTail;
            IntegrityFailure = integrityFailure;
            IntegrityDetail = integrityDetail;
            Timeline = timeline;
            DeltaBlobCount = deltaBlobCount;

            var baseSnapshotDurable = false;
            for (var i = 0; i < cuts.Count; i++)
            {
                if (cuts[i] is RecordingOpened opened)
                {
                    baseSnapshotDurable = blobs.ContainsKey(opened.BaseSnapshot);
                    break;
                }
            }

            Facts = new ArtifactFacts(baseSnapshotDurable, cuts, integrityFailure);
        }

        public int MajorVersion { get; }

        public int MinorVersion { get; }

        public string ArtifactId { get; }

        public RuntimeIncarnationId Incarnation { get; }

        public ReplayComparisonProfile? Profile { get; }

        public ValueArray<EvidenceCut> Cuts { get; }

        public bool TruncatedTail { get; }

        public bool IntegrityFailure { get; }

        public string? IntegrityDetail { get; }

        public ArtifactFacts Facts { get; }

        public ValueArray<TimelineRecord> Timeline { get; }

        public int DeltaBlobCount { get; }

        public bool TryGetBlob(ContentId id, out byte[] canonicalPayload)
        {
            if (_blobs.TryGetValue(id, out var stored))
            {
                canonicalPayload = new byte[stored.Length];
                Array.Copy(stored, canonicalPayload, stored.Length);
                return true;
            }

            canonicalPayload = Array.Empty<byte>();
            return false;
        }
    }

    public static class ArtifactReader
    {
        public static ArtifactReadResult Read(byte[] data, ArtifactReadLimits limits)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            if (limits == null)
            {
                throw new ArgumentNullException(nameof(limits));
            }

            if (data.LongLength > limits.MaxArtifactBytes)
            {
                throw new RecordingFormatException(
                    "OverBudget",
                    -1,
                    "The artifact exceeds the caller's read budget."
                );
            }

            var position = 0;
            string artifactId;
            RuntimeIncarnationId incarnation;
            int major;
            int minor;
            try
            {
                var header = new PayloadReader(data, limits.MaxStringLength);
                if (
                    header.ReadByte() != 0x53
                    || header.ReadByte() != 0x52
                    || header.ReadByte() != 0x52
                    || header.ReadByte() != 0x45
                )
                {
                    throw new RecordingFormatException(
                        "BadMagic",
                        0,
                        "The file does not start with the SRRE magic."
                    );
                }

                major = header.ReadVaruint();
                minor = header.ReadVaruint();
                if (major != RecordingSchema.MajorVersion)
                {
                    throw new RecordingFormatException(
                        "UnsupportedVersion",
                        4,
                        "Unsupported RecordingEventSchema major version " + major + "."
                    );
                }

                artifactId = header.ReadString();
                incarnation = new RuntimeIncarnationId(header.ReadString());
                position = header.Position;
            }
            catch (CodecFormatException exception)
            {
                throw new RecordingFormatException(
                    exception.Code,
                    exception.Position,
                    exception.Message
                );
            }
            catch (ArgumentException exception)
            {
                // フレーム化されたヘッダーでも、識別子が契約の文法に反していれば、
                // それもアーティファクトではありません（リーダーの契約として、読めない
                // ヘッダーは構造化された例外を投げます）。
                throw new RecordingFormatException(
                    "InvalidStructure",
                    0,
                    "The header is invalid: " + exception.Message
                );
            }

            var cuts = new List<EvidenceCut>();
            var blobs = new Dictionary<ContentId, byte[]>();
            var chainDepths = new Dictionary<ContentId, int>();
            var timeline = new List<TimelineRecord>();
            var deltaBlobCount = 0;
            var totalBlobBytes = 0L;
            ReplayComparisonProfile? profile = null;
            var truncated = false;
            var integrityFailure = false;
            string? integrityDetail = null;

            void Degrade(string detail)
            {
                if (!integrityFailure)
                {
                    integrityFailure = true;
                    integrityDetail = detail;
                }
            }

            var recordCount = 0;
            var sawOpened = false;
            while (position < data.Length)
            {
                if (++recordCount > limits.MaxRecordCount)
                {
                    throw new RecordingFormatException(
                        "OverBudget",
                        position,
                        "The artifact exceeds the record-count budget."
                    );
                }

                if (
                    !TryReadRecord(
                        data,
                        ref position,
                        limits,
                        out var kind,
                        out var payloadStart,
                        out var payloadLength
                    )
                )
                {
                    truncated = true;
                    break;
                }

                var payload = new byte[payloadLength];
                Array.Copy(data, payloadStart, payload, 0, payloadLength);
                try
                {
                    switch (kind)
                    {
                        case (byte)RecordKind.EvidenceCut:
                        {
                            var reader = new PayloadReader(payload, limits.MaxStringLength);
                            var cut = RecordingPayloadCodec.ReadCut(reader);
                            reader.ExpectEnd();

                            // blob は参照より先、というのがバイト順です（ADR 0016）。
                            // アーティファクトがまだ運んでいない、あるいは最後まで運ばない
                            // blob を参照するカットは、証拠ではなく、完全性の失敗です。
                            foreach (var reference in EvidenceSemantics.ReferencedContentIds(cut))
                            {
                                if (!blobs.ContainsKey(reference))
                                {
                                    Degrade(
                                        "Record "
                                            + recordCount
                                            + " references a blob the artifact does not carry before it."
                                    );
                                }
                            }

                            if (cut is RecordingOpened openedCut)
                            {
                                sawOpened = true;
                                if (profile == null)
                                {
                                    Degrade("E1 appears before the comparison-profile record.");
                                }
                                else if (!profile.Reference.Equals(openedCut.Profile))
                                {
                                    Degrade(
                                        "The embedded profile does not match E1's pinned reference."
                                    );
                                }
                            }

                            cuts.Add(cut);
                            break;
                        }

                        case (byte)RecordKind.Blob:
                        {
                            var reader = new PayloadReader(payload, limits.MaxStringLength);
                            var id = RecordingPayloadCodec.ReadContentId(reader);
                            var length = reader.ReadCount(1);
                            if (length > limits.MaxBlobBytes)
                            {
                                throw new RecordingFormatException(
                                    "OverBudget",
                                    payloadStart,
                                    "A blob exceeds the blob budget."
                                );
                            }

                            totalBlobBytes += length;
                            if (totalBlobBytes > limits.MaxTotalBlobBytes)
                            {
                                throw new RecordingFormatException(
                                    "OverBudget",
                                    payloadStart,
                                    "The artifact exceeds the aggregate decoded-blob budget."
                                );
                            }

                            var bytes = new byte[length];
                            for (var i = 0; i < length; i++)
                            {
                                bytes[i] = reader.ReadByte();
                            }

                            reader.ExpectEnd();
                            if (!VerifyBlob(id, bytes))
                            {
                                Degrade("A blob does not verify against its ContentId.");
                            }
                            else
                            {
                                blobs[id] = bytes;
                                chainDepths[id] = 0;
                            }

                            break;
                        }

                        case (byte)RecordKind.DeltaBlob:
                        {
                            // 差分 blob は、アーティファクトがすでに運んでいるベースに対して
                            // その場で再構築します（blob は参照より先、というのがバイト順です）。
                            // そのあとは丸ごとの blob とまったく同じように確認します。
                            // 使う前に確認するのであって、ライターを信用するのではありません（1.1）。
                            var reader = new PayloadReader(payload, limits.MaxStringLength);
                            var id = RecordingPayloadCodec.ReadContentId(reader);
                            var baseId = RecordingPayloadCodec.ReadContentId(reader);
                            // 結果／接頭辞／接尾辞は再構築のための長さで、ストリームに
                            // あるバイトではありません。ペイロードから読むのは挿入部分だけで、
                            // その件数をペイロードと照らし合わせます。
                            var resultLength = reader.ReadVaruint();
                            if (resultLength > limits.MaxBlobBytes)
                            {
                                throw new RecordingFormatException(
                                    "OverBudget",
                                    payloadStart,
                                    "A delta blob exceeds the blob budget."
                                );
                            }

                            // 増幅への備えです。小さな差分レコードが大きな結果を宣言する
                            // ことがあります。デコードした全体の予算はメモリ確保の前に
                            // 適用しますので、大きさの決まったファイルが際限なく
                            // 展開されてしまうことはありません。
                            totalBlobBytes += resultLength;
                            if (totalBlobBytes > limits.MaxTotalBlobBytes)
                            {
                                throw new RecordingFormatException(
                                    "OverBudget",
                                    payloadStart,
                                    "The artifact exceeds the aggregate decoded-blob budget."
                                );
                            }

                            var prefix = reader.ReadVaruint();
                            var suffix = reader.ReadVaruint();
                            var insert = reader.ReadCount(1);
                            var insertBytes = new byte[insert];
                            for (var i = 0; i < insert; i++)
                            {
                                insertBytes[i] = reader.ReadByte();
                            }

                            reader.ExpectEnd();
                            if (!blobs.TryGetValue(baseId, out var baseBytes))
                            {
                                Degrade(
                                    "Record "
                                        + recordCount
                                        + " delta-references a blob the artifact does not carry before it."
                                );
                                break;
                            }

                            if (
                                (long)prefix + insert + suffix != resultLength
                                || (long)prefix + suffix > baseBytes.Length
                            )
                            {
                                Degrade(
                                    "Record " + recordCount + " carries an inconsistent delta."
                                );
                                break;
                            }

                            var depth = chainDepths[baseId] + 1;
                            if (depth > RecordingSchema.MaxDeltaChainDepth)
                            {
                                Degrade(
                                    "Record "
                                        + recordCount
                                        + " exceeds the delta chain depth bound."
                                );
                                break;
                            }

                            var bytes = new byte[resultLength];
                            Array.Copy(baseBytes, 0, bytes, 0, prefix);
                            Array.Copy(insertBytes, 0, bytes, prefix, insert);
                            Array.Copy(
                                baseBytes,
                                baseBytes.Length - suffix,
                                bytes,
                                prefix + insert,
                                suffix
                            );
                            if (!VerifyBlob(id, bytes))
                            {
                                Degrade("A delta blob does not verify against its ContentId.");
                            }
                            else
                            {
                                blobs[id] = bytes;
                                chainDepths[id] = depth;
                                deltaBlobCount++;
                            }

                            break;
                        }

                        case (byte)RecordKind.ComparisonProfile:
                        {
                            if (profile != null)
                            {
                                Degrade(
                                    "The artifact carries more than one comparison-profile record."
                                );
                                break;
                            }

                            var reader = new PayloadReader(payload, limits.MaxStringLength);
                            profile = RecordingPayloadCodec.ReadProfile(reader);
                            reader.ExpectEnd();
                            break;
                        }

                        case (byte)RecordKind.Timeline:
                        {
                            // 落としてもよい診断情報です。種類が分かればデコードし、
                            // 分からなければ読み飛ばします。どちらでもクロージャと
                            // 分類からは外してあります（ADR 0016）。
                            var reader = new PayloadReader(payload, limits.MaxStringLength);
                            var entry = RecordingPayloadCodec.ReadTimeline(reader);
                            if (entry != null)
                            {
                                reader.ExpectEnd();
                                timeline.Add(entry);
                            }

                            break;
                        }

                        default:
                            // 新しいマイナー版数で増えたレコードの種類です。追加的なものなので読み飛ばします。
                            break;
                    }
                }
                catch (CodecFormatException exception)
                {
                    // コミット済みでも形式がおかしいレコードは、書き込みが切れたものと
                    // まったく同じようにアーティファクトを切り捨てます。そのうえで、状態も
                    // 落とします。「最初に現れた、切れたレコードか不正なレコードで切り捨てる」
                    // という決まりです（ADR 0016）。
                    Degrade(
                        "Record "
                            + recordCount
                            + " is malformed: "
                            + exception.Code
                            + " — "
                            + exception.Message
                    );
                    truncated = true;
                    break;
                }
                catch (ArgumentException exception)
                {
                    Degrade(
                        "Record " + recordCount + " violates a cut invariant: " + exception.Message
                    );
                    truncated = true;
                    break;
                }
            }

            if (sawOpened && profile == null)
            {
                Degrade("An opened artifact carries no comparison-profile record.");
            }

            // 証拠シーケンスは追加した位置そのものです。単調に増え、0から途切れなく
            // 続きます（ADR 0015／0016）。途切れは構造上の失敗です。
            for (var i = 0; i < cuts.Count; i++)
            {
                if (cuts[i].Sequence.Value != (ulong)i)
                {
                    Degrade("Evidence sequences are not contiguous at position " + i + ".");
                    break;
                }
            }

            return new ArtifactReadResult(
                major,
                minor,
                artifactId,
                incarnation,
                profile,
                ValueArray<EvidenceCut>.From(cuts.ToArray()),
                blobs,
                truncated,
                integrityFailure,
                integrityDetail,
                ValueArray<TimelineRecord>.From(timeline.ToArray()),
                deltaBlobCount
            );
        }

        private static bool TryReadRecord(
            byte[] data,
            ref int position,
            ArtifactReadLimits limits,
            out byte kind,
            out int payloadStart,
            out int payloadLength
        )
        {
            kind = 0;
            payloadStart = 0;
            payloadLength = 0;
            var start = position;
            if (data.Length - position < 1)
            {
                return false;
            }

            kind = data[position];
            var cursor = position + 1;

            // ペイロードの長さを、上限のある varint として読み取ります。
            var value = 0L;
            var shift = 0;
            byte group;
            var bytesRead = 0;
            do
            {
                if (cursor >= data.Length || bytesRead == 5)
                {
                    position = start;
                    return false;
                }

                group = data[cursor++];
                value |= (long)(group & 0x7F) << shift;
                shift += 7;
                bytesRead++;
            } while ((group & 0x80) != 0);

            if (bytesRead > 1 && (group & 0x7F) == 0)
            {
                // 末尾で最小形でないフレーミングがあれば、書き込みが切れたものとして読みます。
                position = start;
                return false;
            }

            if (value > limits.MaxRecordBytes)
            {
                // 完全にコミットされたうえで予算を超えているレコードは、予算違反として
                // 呼び出し側に見えなければなりません。リソースを理由に断ることが、クラッシュで
                // 切り捨てられたことと見分けがつかなくなるのは避けます。コミットされた
                // レコードに満たないものは、書き込みが切れたものとして扱います。
                var overEnd = (long)cursor + value + 5;
                if (overEnd <= data.LongLength && IsCommitted(data, start, cursor, (long)value))
                {
                    throw new RecordingFormatException(
                        "OverBudget",
                        start,
                        "A committed record exceeds the record budget."
                    );
                }

                position = start;
                return false;
            }

            payloadLength = (int)value;
            payloadStart = cursor;
            var afterPayload = (long)cursor + payloadLength;
            if (afterPayload + 5 > data.LongLength)
            {
                position = start;
                return false;
            }

            var crcOffset = (int)afterPayload;
            var expectedCrc =
                ((uint)data[crcOffset] << 24)
                | ((uint)data[crcOffset + 1] << 16)
                | ((uint)data[crcOffset + 2] << 8)
                | data[crcOffset + 3];
            var actualCrc = Crc32C.Compute(new ReadOnlySpan<byte>(data, start, crcOffset - start));
            if (expectedCrc != actualCrc || data[crcOffset + 4] != RecordingSchema.CommitByte)
            {
                position = start;
                return false;
            }

            position = crcOffset + 5;
            return true;
        }

        private static bool IsCommitted(
            byte[] data,
            int recordStart,
            int payloadStart,
            long payloadLength
        )
        {
            var crcOffset = payloadStart + payloadLength;
            var expectedCrc =
                ((uint)data[crcOffset] << 24)
                | ((uint)data[crcOffset + 1] << 16)
                | ((uint)data[crcOffset + 2] << 8)
                | data[crcOffset + 3];
            var actualCrc = Crc32C.Compute(
                new ReadOnlySpan<byte>(data, recordStart, (int)(crcOffset - recordStart))
            );
            return expectedCrc == actualCrc && data[crcOffset + 4] == RecordingSchema.CommitByte;
        }

        private static bool VerifyBlob(ContentId id, byte[] payload)
        {
            if (!string.Equals(id.DigestAlgorithmId, "sha256", StringComparison.Ordinal))
            {
                // このリーダーが確認できないアルゴリズムの blob は、確認できない blob であって、
                // 信用できる blob ではありません。
                return false;
            }

            using (var sha = SHA256.Create())
            {
                return DigestValue.From(sha.ComputeHash(payload)).Equals(id.Digest);
            }
        }
    }
}
