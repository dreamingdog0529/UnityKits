using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// Immutable point-in-time snapshot of all nodes and state providers in a <see cref="SignalHost"/>.
    /// </summary>
    public sealed class SignalStateSnapshot
    {
        private static readonly JsonWriterOptions _canonicalWriterOptions = new JsonWriterOptions
        {
            Indented = false,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        private readonly Lazy<(string Json, string Digest)> _canonical;

        /// <summary>
        /// Initializes a new <see cref="SignalStateSnapshot"/> and computes its canonical JSON and SHA-256 digest.
        /// </summary>
        public SignalStateSnapshot(
            long revision,
            DateTimeOffset capturedAtUtc,
            IReadOnlyList<SignalNodeSnapshot> nodes,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, SignalValue>>? states = null
        )
        {
            if (nodes is null)
            {
                throw new ArgumentNullException(nameof(nodes));
            }

            Revision = revision;
            CapturedAtUtc = capturedAtUtc;

            var sortedNodes = new List<SignalNodeSnapshot>(nodes.Count);
            for (var i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                if (node is null)
                {
                    throw new ArgumentException("Nodes must not contain null elements.", nameof(nodes));
                }

                sortedNodes.Add(node);
            }

            sortedNodes.Sort((left, right) => string.CompareOrdinal(left.Id, right.Id));
            Nodes = sortedNodes.AsReadOnly();

            var sortedStates = new SortedDictionary<string, IReadOnlyDictionary<string, SignalValue>>(
                StringComparer.Ordinal
            );
            if (states is not null)
            {
                foreach (var source in states)
                {
                    if (string.IsNullOrWhiteSpace(source.Key) || source.Value is null)
                    {
                        continue;
                    }

                    var sortedFields = new SortedDictionary<string, SignalValue>(StringComparer.Ordinal);
                    foreach (var field in source.Value)
                    {
                        if (!string.IsNullOrWhiteSpace(field.Key))
                        {
                            sortedFields[field.Key] = field.Value;
                        }
                    }

                    sortedStates[source.Key] = new ReadOnlyDictionary<string, SignalValue>(sortedFields);
                }
            }

            States = new ReadOnlyDictionary<string, IReadOnlyDictionary<string, SignalValue>>(sortedStates);
            _canonical = new Lazy<(string Json, string Digest)>(
                () => ComputeCanonicalRepresentation(Nodes, States),
                LazyThreadSafetyMode.ExecutionAndPublication
            );
        }

        /// <summary>Gets the host revision at which this snapshot was captured.</summary>
        public long Revision { get; }

        /// <summary>Gets the UTC timestamp when this snapshot was captured.</summary>
        public DateTimeOffset CapturedAtUtc { get; }

        /// <summary>Gets the ordinal-sorted list of node snapshots.</summary>
        public IReadOnlyList<SignalNodeSnapshot> Nodes { get; }

        /// <summary>Gets the sorted dictionary of state provider key-value maps.</summary>
        public IReadOnlyDictionary<string, IReadOnlyDictionary<string, SignalValue>> States { get; }

        /// <summary>Gets the canonical JSON representation used to compute <see cref="Digest"/>.</summary>
        public string CanonicalJson => _canonical.Value.Json;

        /// <summary>Gets the SHA-256 content digest of <see cref="CanonicalJson"/> prefixed with <c>sha256:</c>.</summary>
        public string Digest => _canonical.Value.Digest;

        /// <summary>Attempts to find a node snapshot by its identifier.</summary>
        public bool TryGetNode(string id, out SignalNodeSnapshot? node)
        {
            if (!string.IsNullOrEmpty(id))
            {
                var low = 0;
                var high = Nodes.Count - 1;
                while (low <= high)
                {
                    var mid = low + ((high - low) >> 1);
                    var candidate = Nodes[mid];
                    var comparison = string.CompareOrdinal(candidate.Id, id);
                    if (comparison == 0)
                    {
                        node = candidate;
                        return true;
                    }

                    if (comparison < 0)
                    {
                        low = mid + 1;
                    }
                    else
                    {
                        high = mid - 1;
                    }
                }
            }

            node = null;
            return false;
        }

        private static (string Json, string Digest) ComputeCanonicalRepresentation(
            IReadOnlyList<SignalNodeSnapshot> nodes,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, SignalValue>> states
        )
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, _canonicalWriterOptions))
            {
                writer.WriteStartObject();

                writer.WriteStartArray("nodes");
                for (var i = 0; i < nodes.Count; i++)
                {
                    WriteNode(writer, nodes[i]);
                }

                writer.WriteEndArray();

                writer.WriteStartObject("states");
                foreach (var source in states)
                {
                    writer.WriteStartObject(source.Key);
                    foreach (var field in source.Value)
                    {
                        writer.WritePropertyName(field.Key);
                        field.Value.WriteTo(writer);
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            if (!buffer.TryGetBuffer(out var segment) || segment.Array is null)
            {
                var fallback = buffer.ToArray();
                var fallbackJson = Encoding.UTF8.GetString(fallback);
                using var fallbackSha256 = SHA256.Create();
                return (fallbackJson, FormatSha256(fallbackSha256.ComputeHash(fallback)));
            }

            var json = Encoding.UTF8.GetString(segment.Array, segment.Offset, segment.Count);
            using var sha256 = SHA256.Create();
            var hash = sha256.ComputeHash(segment.Array, segment.Offset, segment.Count);
            var digest = FormatSha256(hash);
            return (json, digest);
        }

        private static void WriteNode(Utf8JsonWriter writer, SignalNodeSnapshot node)
        {
            writer.WriteStartObject();
            writer.WriteString("id", node.Id);
            writer.WriteString("kind", node.Kind.ToString());
            writer.WriteBoolean("isEnabled", node.IsEnabled);

            if (node.Label is not null)
            {
                writer.WriteString("label", node.Label);
            }

            if (node.ParentId is not null)
            {
                writer.WriteString("parentId", node.ParentId);
            }

            if (!node.Value.IsNull)
            {
                writer.WritePropertyName("value");
                node.Value.WriteTo(writer);
            }

            writer.WriteStartArray("actions");
            for (var i = 0; i < node.Actions.Count; i++)
            {
                writer.WriteStringValue(node.Actions[i]);
            }

            writer.WriteEndArray();

            if (node.Range is not null)
            {
                writer.WriteStartObject("range");
                writer.WriteNumber("min", node.Range.Min);
                writer.WriteNumber("max", node.Range.Max);
                if (node.Range.Step.HasValue)
                {
                    writer.WriteNumber("step", node.Range.Step.Value);
                }

                writer.WriteEndObject();
            }

            if (node.Options is not null)
            {
                writer.WriteStartArray("options");
                for (var i = 0; i < node.Options.Items.Count; i++)
                {
                    writer.WriteStringValue(node.Options.Items[i]);
                }

                writer.WriteEndArray();
            }

            if (node.Attributes.Count > 0)
            {
                writer.WriteStartObject("attributes");
                foreach (var attr in node.Attributes)
                {
                    writer.WritePropertyName(attr.Key);
                    attr.Value.WriteTo(writer);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        private static string FormatSha256(byte[] hash)
        {
            const string hex = "0123456789abcdef";
            var chars = new char[7 + (hash.Length * 2)];
            "sha256:".CopyTo(0, chars, 0, 7);
            for (var i = 0; i < hash.Length; i++)
            {
                chars[7 + (i * 2)] = hex[hash[i] >> 4];
                chars[7 + (i * 2) + 1] = hex[hash[i] & 0x0F];
            }

            return new string(chars);
        }
    }
}
