using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace UnityKits.Debug.Signals
{
    public sealed class SignalStateSnapshot
    {
        private static readonly JsonSerializerOptions _compactOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
        };

        private static readonly JsonSerializerOptions _indentedOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
        };

        private readonly Dictionary<string, SignalSectionSnapshot> _sectionsByName;
        private readonly Dictionary<string, SignalNodeSnapshot> _nodesById;

        public SignalStateSnapshot(
            long revision,
            DateTimeOffset capturedAtUtc,
            IReadOnlyList<SignalSectionSnapshot> sections,
            IReadOnlyList<SignalNodeSnapshot> nodes
        )
        {
            if (sections is null)
            {
                throw new ArgumentNullException(nameof(sections));
            }

            if (nodes is null)
            {
                throw new ArgumentNullException(nameof(nodes));
            }

            Revision = revision;
            CapturedAtUtc = capturedAtUtc;

            var sectionCopy = new SignalSectionSnapshot[sections.Count];
            _sectionsByName = new Dictionary<string, SignalSectionSnapshot>(sections.Count, StringComparer.Ordinal);
            for (var i = 0; i < sections.Count; i++)
            {
                var section = sections[i]
                    ?? throw new ArgumentException("Sections must not contain null.", nameof(sections));
                sectionCopy[i] = section;
                _sectionsByName[section.Name] = section;
            }

            Array.Sort(sectionCopy, static (a, b) => string.CompareOrdinal(a.Name, b.Name));
            Sections = Array.AsReadOnly(sectionCopy);

            var nodeCopy = new SignalNodeSnapshot[nodes.Count];
            _nodesById = new Dictionary<string, SignalNodeSnapshot>(nodes.Count, StringComparer.Ordinal);
            for (var i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i] ?? throw new ArgumentException("Nodes must not contain null.", nameof(nodes));
                nodeCopy[i] = node;
                _nodesById[node.Id] = node;
            }

            Array.Sort(nodeCopy, static (a, b) => string.CompareOrdinal(a.Id, b.Id));
            Nodes = Array.AsReadOnly(nodeCopy);
        }

        public long Revision { get; }

        public DateTimeOffset CapturedAtUtc { get; }

        public IReadOnlyList<SignalSectionSnapshot> Sections { get; }

        public IReadOnlyList<SignalNodeSnapshot> Nodes { get; }

        public bool TryGetSection(string name, [NotNullWhen(true)] out SignalSectionSnapshot? section)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                section = null;
                return false;
            }

            return _sectionsByName.TryGetValue(name, out section);
        }

        public bool TryGetNode(string id, [NotNullWhen(true)] out SignalNodeSnapshot? node)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                node = null;
                return false;
            }

            return _nodesById.TryGetValue(id, out node);
        }

        public string ToJson(bool indented = false)
        {
            var payload = new SnapshotJsonPayload(this);
            return JsonSerializer.Serialize(payload, indented ? _indentedOptions : _compactOptions);
        }

        private sealed class SnapshotJsonPayload
        {
            public SnapshotJsonPayload(SignalStateSnapshot snapshot)
            {
                Revision = snapshot.Revision;
                CapturedAtUtc = snapshot.CapturedAtUtc;
                Sections = snapshot.Sections;
                Nodes = new NodeJsonPayload[snapshot.Nodes.Count];
                for (var i = 0; i < snapshot.Nodes.Count; i++)
                {
                    Nodes[i] = new NodeJsonPayload(snapshot.Nodes[i]);
                }
            }

            public long Revision { get; }

            public DateTimeOffset CapturedAtUtc { get; }

            public IReadOnlyList<SignalSectionSnapshot> Sections { get; }

            public NodeJsonPayload[] Nodes { get; }
        }

        private sealed class NodeJsonPayload
        {
            public NodeJsonPayload(SignalNodeSnapshot node)
            {
                Id = node.Id;
                Label = node.Label;
                Kind = node.Kind;
                IsEnabled = node.IsEnabled;
                Actions = node.Actions;
                Value = node.Value.IsNone ? null : node.Value.ToJsonElement();
                ParentId = node.ParentId;
                Range = node.Range;
                Options = node.Options?.Values;
                Error = node.Error;
            }

            public string Id { get; }

            public string Label { get; }

            public SignalNodeKind Kind { get; }

            public bool IsEnabled { get; }

            public IReadOnlyList<string> Actions { get; }

            public JsonElement? Value { get; }

            public string? ParentId { get; }

            public SignalRange? Range { get; }

            public IReadOnlyList<string>? Options { get; }

            public string? Error { get; }
        }
    }
}
