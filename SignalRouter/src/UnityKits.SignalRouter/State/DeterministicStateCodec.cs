using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using UnityKits.SignalRouter.Codec.Shared;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public sealed class DeterministicStateCodec : IDeterministicStateCodec
    {
        public const string AlgorithmId = Digest.Sha256Algorithm;

        public const int RepresentationVersion = 1;

        private const int MinNodeBytes = 8;
        private const int MinAttributeBytes = 3;
        private const int MinCapabilityBytes = 5;
        private const int MinSourceBytes = 9;
        private const int MinFieldBytes = 3;
        private const int MinNameBytes = 2;
        private const int MinCoverageEntryBytes = 4;

        public static DeterministicStateCodec Default { get; } = new DeterministicStateCodec();

        public CanonicalStateResult Encode(ObservationSnapshot snapshot)
        {
            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }

            var payload = EncodePayload(snapshot);
            using var sha = SHA256.Create();
            return new CanonicalStateResult(Digest.From(sha.ComputeHash(payload), AlgorithmId), payload);
        }

        public ObservationSnapshot Decode(byte[] canonicalPayload, string instanceId, long revision)
        {
            if (canonicalPayload == null)
            {
                throw new ArgumentNullException(nameof(canonicalPayload));
            }

            ContractGrammar.ValidateIdentifier(instanceId, nameof(instanceId));

            ObservationSnapshot snapshot;
            try
            {
                var reader = new PayloadReader(canonicalPayload);
                snapshot = DecodePayload(reader, instanceId, revision);
                reader.ExpectEnd();
            }
            catch (CodecFormatException exception)
            {
                throw new CanonicalStateFormatException(exception.Code, exception.Position, exception.Message);
            }

            var writer = PayloadWriter.Rent();
            try
            {
                WritePayload(ref writer, snapshot);
                if (!writer.WrittenSpan.SequenceEqual(canonicalPayload))
                {
                    throw new CanonicalStateFormatException("NonCanonical", -1, "The payload is not in canonical form.");
                }
            }
            finally
            {
                writer.Dispose();
            }

            return snapshot;
        }

        public static bool Verify(Digest contentDigest, byte[] canonicalPayload)
        {
            if (canonicalPayload == null)
            {
                throw new ArgumentNullException(nameof(canonicalPayload));
            }

            if (contentDigest.IsDefault || !string.Equals(contentDigest.Algorithm, AlgorithmId, StringComparison.Ordinal))
            {
                return false;
            }

            using var sha = SHA256.Create();
            return Digest.From(sha.ComputeHash(canonicalPayload), AlgorithmId).Equals(contentDigest);
        }

        private static byte[] EncodePayload(ObservationSnapshot snapshot)
        {
            var writer = PayloadWriter.Rent();
            try
            {
                WritePayload(ref writer, snapshot);
                return writer.ToArray();
            }
            finally
            {
                writer.Dispose();
            }
        }

        private static void WritePayload(ref PayloadWriter writer, ObservationSnapshot snapshot)
        {
            writer.WriteMagic(0x53, 0x52, 0x43, 0x53);
            writer.WriteVaruint(RepresentationVersion);

            WriteVersionedId(ref writer, snapshot.Basis.ViewId, snapshot.Basis.ViewVersion);
            writer.WriteString(snapshot.Basis.Domain);
            writer.WriteString(snapshot.Basis.Scope);

            writer.WriteVaruint(snapshot.Nodes.Length);
            for (var i = 0; i < snapshot.Nodes.Length; i++)
            {
                var node = snapshot.Nodes[i];
                writer.WriteString(node.Key);
                writer.WriteString(node.Role.Value);
                if (node.Parent != null)
                {
                    writer.WriteRaw(0x01);
                    writer.WriteString(node.Parent);
                }
                else
                {
                    writer.WriteRaw(0x00);
                }

                writer.WriteVaruint(node.Attributes.Length);
                for (var a = 0; a < node.Attributes.Length; a++)
                {
                    var attribute = node.Attributes[a];
                    writer.WriteString(attribute.Name);
                    if (attribute.Redacted)
                    {
                        writer.WriteRaw(0x01);
                    }
                    else
                    {
                        writer.WriteRaw(0x00);
                        WriteValue(ref writer, attribute.Value);
                    }
                }

                writer.WriteVaruint(node.Capabilities.Length);
                for (var c = 0; c < node.Capabilities.Length; c++)
                {
                    var capability = node.Capabilities[c];
                    WriteVersionedId(ref writer, capability.Capability.Value, ContractGrammar.DefaultVersion);
                    writer.WriteBool(capability.Available);
                }

                writer.WriteVaruint(node.VisibleChildCount);
            }

            writer.WriteVaruint(snapshot.Sources.Length);
            for (var i = 0; i < snapshot.Sources.Length; i++)
            {
                var source = snapshot.Sources[i];
                writer.WriteString(source.Key);
                WriteVersionedId(ref writer, source.ContractId, source.ContractVersion);
                if (source.Omission.HasValue)
                {
                    writer.WriteRaw(0x01);
                    writer.WriteString(CoverageReasonCodes.ToCode(source.Omission.Value));
                }
                else
                {
                    writer.WriteRaw(0x00);
                }

                writer.WriteVaruint(source.Fields.Length);
                for (var f = 0; f < source.Fields.Length; f++)
                {
                    var field = source.Fields[f];
                    writer.WriteString(field.Name);
                    WriteValue(ref writer, field.Value);
                }

                writer.WriteVaruint(source.RedactedFieldNames.Length);
                for (var r = 0; r < source.RedactedFieldNames.Length; r++)
                {
                    writer.WriteString(source.RedactedFieldNames[r]);
                }
            }

            writer.WriteBool(snapshot.Coverage.RootTruncated);
            writer.WriteVaruint(snapshot.Coverage.Entries.Length);
            for (var i = 0; i < snapshot.Coverage.Entries.Length; i++)
            {
                var entry = snapshot.Coverage.Entries[i];
                writer.WriteString(entry.Region.Value);
                writer.WriteString(CoverageReasonCodes.ToCode(entry.Reason));
            }
        }

        private static void WriteVersionedId(ref PayloadWriter writer, string id, string version)
        {
            if (!ContractGrammar.TryParseVersion(version, out var major, out var minor))
            {
                major = 1;
                minor = 0;
            }

            writer.WriteString(id);
            writer.WriteVaruint(major);
            writer.WriteVaruint(minor);
        }

        private static void WriteValue(ref PayloadWriter writer, FieldValue value)
        {
            switch (value.Kind)
            {
                case FieldValueKind.String:
                    writer.WriteRaw(0x01);
                    writer.WriteString(value.AsString);
                    break;
                case FieldValueKind.Integer:
                    writer.WriteRaw(0x02);
                    writer.WriteInt64(value.AsInteger);
                    break;
                case FieldValueKind.Boolean:
                    writer.WriteRaw(0x03);
                    writer.WriteBool(value.AsBoolean);
                    break;
                case FieldValueKind.Float:
                    writer.WriteRaw(0x04);
                    writer.WriteFloatBits(value.AsFloat);
                    break;
                default:
                    writer.WriteRaw(0x05);
                    break;
            }
        }

        private static ObservationSnapshot DecodePayload(PayloadReader reader, string instanceId, long revision)
        {
            var magicStart = reader.Position;
            if (reader.ReadByte() != 0x53 || reader.ReadByte() != 0x52 || reader.ReadByte() != 0x43 || reader.ReadByte() != 0x53)
            {
                throw new CanonicalStateFormatException("BadMagic", magicStart, "The payload does not start with the SRCS magic.");
            }

            var versionStart = reader.Position;
            var version = reader.ReadVaruint();
            if (version != RepresentationVersion)
            {
                throw new CanonicalStateFormatException("UnsupportedVersion", versionStart, "Unsupported canonical representation version " + version + ".");
            }

            try
            {
                var viewId = reader.ReadString();
                var viewMajor = reader.ReadVaruint();
                var viewMinor = reader.ReadVaruint();
                var viewVersion = ContractGrammar.FormatVersion(viewMajor, viewMinor);
                var domain = reader.ReadString();
                var scope = reader.ReadString();

                var nodeCount = reader.ReadCount(MinNodeBytes);
                var nodes = new List<ObservedNode>(nodeCount);
                for (var i = 0; i < nodeCount; i++)
                {
                    nodes.Add(ReadNode(reader));
                }

                var sourceCount = reader.ReadCount(MinSourceBytes);
                var sources = new List<ObservedSource>(sourceCount);
                for (var i = 0; i < sourceCount; i++)
                {
                    sources.Add(ReadSource(reader));
                }

                var rootTruncated = reader.ReadBool();
                var entryCount = reader.ReadCount(MinCoverageEntryBytes);
                var entries = new List<CoverageEntry>(entryCount);
                for (var i = 0; i < entryCount; i++)
                {
                    var region = new FieldPath(reader.ReadString());
                    var reasonStart = reader.Position;
                    var reasonCode = reader.ReadString();
                    if (!CoverageReasonCodes.TryFromCode(reasonCode, out var reason))
                    {
                        throw new CanonicalStateFormatException("UnknownReasonCode", reasonStart, "Unknown coverage reason code '" + reasonCode + "'.");
                    }

                    entries.Add(new CoverageEntry(region, reason));
                }

                var coverage = CoverageMap.From(entries, Math.Max(1, checked(entries.Count + (rootTruncated ? 1 : 0))), rootTruncated);

                var basis = new ObservationBasis(instanceId, revision, viewId, domain, scope, viewVersion);
                return new ObservationSnapshot(basis, ImmutableArray.CreateRange(nodes), ImmutableArray.CreateRange(sources), coverage);
            }
            catch (ArgumentException exception)
            {
                throw new CanonicalStateFormatException("InvalidStructure", reader.Position, exception.Message);
            }
        }

        private static ObservedNode ReadNode(PayloadReader reader)
        {
            var key = reader.ReadString();
            var role = new NodeRole(reader.ReadString());
            string? parent = null;
            if (reader.ReadOption())
            {
                parent = reader.ReadString();
            }

            var attributeCount = reader.ReadCount(MinAttributeBytes);
            var attributes = new List<ObservedAttribute>(attributeCount);
            for (var i = 0; i < attributeCount; i++)
            {
                var name = reader.ReadString();
                var redacted = reader.ReadOption();
                attributes.Add(redacted ? new ObservedAttribute(name, default, redacted: true) : new ObservedAttribute(name, ReadValue(reader), redacted: false));
            }

            var capabilityCount = reader.ReadCount(MinCapabilityBytes);
            var capabilities = new List<ObservedCapability>(capabilityCount);
            for (var i = 0; i < capabilityCount; i++)
            {
                var id = reader.ReadString();
                _ = reader.ReadVaruint();
                _ = reader.ReadVaruint();
                var available = reader.ReadBool();
                capabilities.Add(new ObservedCapability(new CapabilityId(id), available));
            }

            var childCount = reader.ReadVaruint();
            return new ObservedNode(key, role, parent, ImmutableArray.CreateRange(attributes), ImmutableArray.CreateRange(capabilities), childCount);
        }

        private static ObservedSource ReadSource(PayloadReader reader)
        {
            var key = reader.ReadString();
            var id = reader.ReadString();
            var major = reader.ReadVaruint();
            var minor = reader.ReadVaruint();
            var contractVersion = ContractGrammar.FormatVersion(major, minor);
            CoverageReason? omission = null;
            if (reader.ReadOption())
            {
                var reasonStart = reader.Position;
                var code = reader.ReadString();
                if (!CoverageReasonCodes.TryFromCode(code, out var reason))
                {
                    throw new CanonicalStateFormatException("UnknownReasonCode", reasonStart, "Unknown coverage reason code '" + code + "'.");
                }

                omission = reason;
            }

            var fieldCount = reader.ReadCount(MinFieldBytes);
            var fields = new List<NamedField>(fieldCount);
            for (var i = 0; i < fieldCount; i++)
            {
                var name = reader.ReadString();
                fields.Add(new NamedField(name, ReadValue(reader)));
            }

            var redactedCount = reader.ReadCount(MinNameBytes);
            var redactedNames = new List<string>(redactedCount);
            for (var i = 0; i < redactedCount; i++)
            {
                redactedNames.Add(reader.ReadString());
            }

            return new ObservedSource(key, id, ImmutableArray.CreateRange(fields), ImmutableArray.CreateRange(redactedNames), omission, contractVersion);
        }

        private static FieldValue ReadValue(PayloadReader reader)
        {
            var tagStart = reader.Position;
            var tag = reader.ReadByte();
            switch (tag)
            {
                case 0x01:
                    return FieldValue.Of(reader.ReadString());
                case 0x02:
                    return FieldValue.Of(reader.ReadInt64());
                case 0x03:
                    return FieldValue.Of(reader.ReadBool());
                case 0x04:
                    return FieldValue.Of(reader.ReadFloatBits());
                case 0x05:
                    return FieldValue.Null;
                default:
                    throw new CanonicalStateFormatException("UnknownValueTag", tagStart, "Unknown value tag 0x" + tag.ToString("X2", CultureInfo.InvariantCulture) + ".");
            }
        }
    }
}
