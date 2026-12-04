using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Codec.Shared;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.Sessions
{
    public sealed class SessionReadResult
    {
        private readonly Dictionary<Digest, byte[]> _blobs;

        internal SessionReadResult(int majorVersion, int minorVersion, string sessionId, string instanceId, ReplayComparisonProfile? profile, ImmutableArray<EvidenceCheckpoint> checkpoints, Dictionary<Digest, byte[]> blobs, bool truncatedTail, bool integrityFailure, string? integrityDetail, ImmutableArray<TimelineRecord> timeline, int deltaBlobCount)
        {
            MajorVersion = majorVersion;
            MinorVersion = minorVersion;
            SessionId = sessionId;
            InstanceId = instanceId;
            Profile = profile;
            Checkpoints = checkpoints;
            _blobs = blobs;
            TruncatedTail = truncatedTail;
            IntegrityFailure = integrityFailure;
            IntegrityDetail = integrityDetail;
            Timeline = timeline;
            DeltaBlobCount = deltaBlobCount;

            var baseSnapshotDurable = false;
            for (var i = 0; i < checkpoints.Length; i++)
            {
                if (checkpoints[i].Kind == CheckpointKind.RecordingOpened)
                {
                    baseSnapshotDurable = blobs.ContainsKey(checkpoints[i].BaseSnapshotDigest);
                    break;
                }
            }

            Facts = new SessionFacts(baseSnapshotDurable, checkpoints, integrityFailure);
        }

        public int MajorVersion { get; }

        public int MinorVersion { get; }

        public string SessionId { get; }

        public string InstanceId { get; }

        public ReplayComparisonProfile? Profile { get; }

        public ImmutableArray<EvidenceCheckpoint> Checkpoints { get; }

        public bool TruncatedTail { get; }

        public bool IntegrityFailure { get; }

        public string? IntegrityDetail { get; }

        public SessionFacts Facts { get; }

        public ImmutableArray<TimelineRecord> Timeline { get; }

        public int DeltaBlobCount { get; }

        public bool TryGetBlob(Digest digest, out byte[] canonicalPayload)
        {
            if (_blobs.TryGetValue(digest, out var stored))
            {
                canonicalPayload = new byte[stored.Length];
                Array.Copy(stored, canonicalPayload, stored.Length);
                return true;
            }

            canonicalPayload = Array.Empty<byte>();
            return false;
        }
    }

    public static class SessionReader
    {
        public static SessionReadResult Read(byte[] data, SessionReadLimits? limits = null)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            var effectiveLimits = limits ?? SessionReadLimits.Default;
            if (data.LongLength > effectiveLimits.MaxSessionBytes)
            {
                throw new SessionFormatException("OverBudget", -1, "The session exceeds the caller's read budget.");
            }

            var position = 0;
            string sessionId;
            string instanceId;
            int major;
            int minor;
            try
            {
                var header = new PayloadReader(data, effectiveLimits.MaxStringLength);
                if (header.ReadByte() != 0x53 || header.ReadByte() != 0x52 || header.ReadByte() != 0x52 || header.ReadByte() != 0x45)
                {
                    throw new SessionFormatException("BadMagic", 0, "The file does not start with the SRRE magic.");
                }

                major = header.ReadVaruint();
                minor = header.ReadVaruint();
                if (major != RecordingSchema.MajorVersion)
                {
                    throw new SessionFormatException("UnsupportedVersion", 4, "Unsupported RecordingSchema major version " + major + ".");
                }

                sessionId = ContractGrammar.ValidateIdentifier(header.ReadString(), "sessionId");
                instanceId = ContractGrammar.ValidateIdentifier(header.ReadString(), "instanceId");
                position = header.Position;
            }
            catch (CodecFormatException exception)
            {
                throw new SessionFormatException(exception.Code, exception.Position, exception.Message);
            }
            catch (ArgumentException exception)
            {
                throw new SessionFormatException("InvalidStructure", 0, "The header is invalid: " + exception.Message);
            }

            var checkpoints = new List<EvidenceCheckpoint>();
            var blobs = new Dictionary<Digest, byte[]>();
            var chainDepths = new Dictionary<Digest, int>();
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
                if (++recordCount > effectiveLimits.MaxRecordCount)
                {
                    throw new SessionFormatException("OverBudget", position, "The session exceeds the record-count budget.");
                }

                if (!TryReadRecord(data, ref position, effectiveLimits, out var kind, out var payloadStart, out var payloadLength))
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
                        case (byte)RecordKind.EvidenceCheckpoint:
                        {
                            var reader = new PayloadReader(payload, effectiveLimits.MaxStringLength);
                            var checkpoint = RecordingPayloadCodec.ReadCheckpoint(reader);
                            reader.ExpectEnd();

                            foreach (var reference in EvidenceRules.ReferencedDigests(checkpoint))
                            {
                                if (!blobs.ContainsKey(reference))
                                {
                                    Degrade("Record " + recordCount + " references a blob the session does not carry before it.");
                                }
                            }

                            if (checkpoint.Kind == CheckpointKind.RecordingOpened)
                            {
                                sawOpened = true;
                                if (profile == null)
                                {
                                    Degrade("RecordingOpened appears before the comparison-profile record.");
                                }
                                else if (!string.Equals(profile.ProfileId, checkpoint.ProfileId, StringComparison.Ordinal) || !string.Equals(profile.Version, checkpoint.ProfileVersion, StringComparison.Ordinal))
                                {
                                    Degrade("The embedded profile does not match RecordingOpened's pinned profile.");
                                }
                            }

                            checkpoints.Add(checkpoint);
                            break;
                        }

                        case (byte)RecordKind.Blob:
                        {
                            var reader = new PayloadReader(payload, effectiveLimits.MaxStringLength);
                            var id = RecordingPayloadCodec.ReadDigest(reader);
                            var length = reader.ReadCount(1);
                            if (length > effectiveLimits.MaxBlobBytes)
                            {
                                throw new SessionFormatException("OverBudget", payloadStart, "A blob exceeds the blob budget.");
                            }

                            totalBlobBytes += length;
                            if (totalBlobBytes > effectiveLimits.MaxTotalBlobBytes)
                            {
                                throw new SessionFormatException("OverBudget", payloadStart, "The session exceeds the aggregate decoded-blob budget.");
                            }

                            var bytes = new byte[length];
                            for (var i = 0; i < length; i++)
                            {
                                bytes[i] = reader.ReadByte();
                            }

                            reader.ExpectEnd();
                            if (!VerifyBlob(id, bytes))
                            {
                                Degrade("A blob does not verify against its Digest.");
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
                            var reader = new PayloadReader(payload, effectiveLimits.MaxStringLength);
                            var id = RecordingPayloadCodec.ReadDigest(reader);
                            var baseId = RecordingPayloadCodec.ReadDigest(reader);
                            var resultLength = reader.ReadVaruint();
                            if (resultLength > effectiveLimits.MaxBlobBytes)
                            {
                                throw new SessionFormatException("OverBudget", payloadStart, "A delta blob exceeds the blob budget.");
                            }

                            totalBlobBytes += resultLength;
                            if (totalBlobBytes > effectiveLimits.MaxTotalBlobBytes)
                            {
                                throw new SessionFormatException("OverBudget", payloadStart, "The session exceeds the aggregate decoded-blob budget.");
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
                                Degrade("Record " + recordCount + " delta-references a blob the session does not carry before it.");
                                break;
                            }

                            if ((long)prefix + insert + suffix != resultLength || (long)prefix + suffix > baseBytes.Length)
                            {
                                Degrade("Record " + recordCount + " carries an inconsistent delta.");
                                break;
                            }

                            var depth = chainDepths[baseId] + 1;
                            if (depth > RecordingSchema.MaxDeltaChainDepth)
                            {
                                Degrade("Record " + recordCount + " exceeds the delta chain depth bound.");
                                break;
                            }

                            var bytes = new byte[resultLength];
                            Array.Copy(baseBytes, 0, bytes, 0, prefix);
                            Array.Copy(insertBytes, 0, bytes, prefix, insert);
                            Array.Copy(baseBytes, baseBytes.Length - suffix, bytes, prefix + insert, suffix);
                            if (!VerifyBlob(id, bytes))
                            {
                                Degrade("A delta blob does not verify against its Digest.");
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
                                Degrade("The session carries more than one comparison-profile record.");
                                break;
                            }

                            var reader = new PayloadReader(payload, effectiveLimits.MaxStringLength);
                            profile = RecordingPayloadCodec.ReadProfile(reader);
                            reader.ExpectEnd();
                            break;
                        }

                        case (byte)RecordKind.Timeline:
                        {
                            var reader = new PayloadReader(payload, effectiveLimits.MaxStringLength);
                            var entry = RecordingPayloadCodec.ReadTimeline(reader);
                            if (entry != null)
                            {
                                reader.ExpectEnd();
                                timeline.Add(entry);
                            }

                            break;
                        }

                        default:
                            break;
                    }
                }
                catch (CodecFormatException exception)
                {
                    Degrade("Record " + recordCount + " is malformed: " + exception.Code + " — " + exception.Message);
                    truncated = true;
                    break;
                }
                catch (ArgumentException exception)
                {
                    Degrade("Record " + recordCount + " violates a checkpoint invariant: " + exception.Message);
                    truncated = true;
                    break;
                }
            }

            if (sawOpened && profile == null)
            {
                Degrade("An opened session carries no comparison-profile record.");
            }

            for (var i = 0; i < checkpoints.Count; i++)
            {
                if (checkpoints[i].Sequence != i)
                {
                    Degrade("Evidence sequences are not contiguous at position " + i + ".");
                    break;
                }
            }

            return new SessionReadResult(major, minor, sessionId, instanceId, profile, ImmutableArray.CreateRange(checkpoints.ToArray()), blobs, truncated, integrityFailure, integrityDetail, ImmutableArray.CreateRange(timeline.ToArray()), deltaBlobCount);
        }

        private static bool TryReadRecord(byte[] data, ref int position, SessionReadLimits limits, out byte kind, out int payloadStart, out int payloadLength)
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
                position = start;
                return false;
            }

            if (value > limits.MaxRecordBytes)
            {
                var overEnd = (long)cursor + value + 5;
                if (overEnd <= data.LongLength && IsCommitted(data, start, cursor, value))
                {
                    throw new SessionFormatException("OverBudget", start, "A committed record exceeds the record budget.");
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
            var expectedCrc = ((uint)data[crcOffset] << 24) | ((uint)data[crcOffset + 1] << 16) | ((uint)data[crcOffset + 2] << 8) | data[crcOffset + 3];
            var actualCrc = Crc32C.Compute(new ReadOnlySpan<byte>(data, start, crcOffset - start));
            if (expectedCrc != actualCrc || data[crcOffset + 4] != RecordingSchema.CommitByte)
            {
                position = start;
                return false;
            }

            position = crcOffset + 5;
            return true;
        }

        private static bool IsCommitted(byte[] data, int recordStart, int payloadStart, long payloadLength)
        {
            var crcOffset = payloadStart + payloadLength;
            var expectedCrc = ((uint)data[crcOffset] << 24) | ((uint)data[crcOffset + 1] << 16) | ((uint)data[crcOffset + 2] << 8) | data[crcOffset + 3];
            var actualCrc = Crc32C.Compute(new ReadOnlySpan<byte>(data, recordStart, (int)(crcOffset - recordStart)));
            return expectedCrc == actualCrc && data[crcOffset + 4] == RecordingSchema.CommitByte;
        }

        private static bool VerifyBlob(Digest digest, byte[] payload)
        {
            if (digest.IsDefault || !string.Equals(digest.Algorithm, Digest.Sha256Algorithm, StringComparison.Ordinal))
            {
                return false;
            }

            return Digest.Sha256(payload).Equals(digest);
        }
    }
}
