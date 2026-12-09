using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace UnityKits.Debug.Signals
{
    internal sealed class SignalRegistry
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, ISignalSection> _sections = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ISignalNode> _nodes = new(StringComparer.Ordinal);
        private ISignalSection[]? _sortedSections;
        private ISignalNode[]? _sortedNodes;

        public int SectionCount
        {
            get
            {
                lock (_gate)
                {
                    return _sections.Count;
                }
            }
        }

        public int NodeCount
        {
            get
            {
                lock (_gate)
                {
                    return _nodes.Count;
                }
            }
        }

        public bool ContainsSection(string name)
        {
            lock (_gate)
            {
                return _sections.ContainsKey(name);
            }
        }

        public bool ContainsNode(string id)
        {
            lock (_gate)
            {
                return _nodes.ContainsKey(id);
            }
        }

        public void AddSection(ISignalSection section)
        {
            lock (_gate)
            {
                if (_sections.ContainsKey(section.Name))
                {
                    throw new ArgumentException(
                        $"A signal section with name '{section.Name}' is already registered.",
                        nameof(section)
                    );
                }

                _sections.Add(section.Name, section);
                _sortedSections = null;
            }
        }

        public bool RemoveSection(string name, ISignalSection expected)
        {
            lock (_gate)
            {
                if (_sections.TryGetValue(name, out var current) && ReferenceEquals(current, expected))
                {
                    _sections.Remove(name);
                    _sortedSections = null;
                    return true;
                }

                return false;
            }
        }

        public void AddNode(ISignalNode node)
        {
            lock (_gate)
            {
                if (_nodes.ContainsKey(node.Id))
                {
                    throw new ArgumentException(
                        $"A signal node with id '{node.Id}' is already registered.",
                        nameof(node)
                    );
                }

                _nodes.Add(node.Id, node);
                _sortedNodes = null;
            }
        }

        public bool RemoveNode(string id, ISignalNode expected)
        {
            lock (_gate)
            {
                if (_nodes.TryGetValue(id, out var current) && ReferenceEquals(current, expected))
                {
                    _nodes.Remove(id);
                    _sortedNodes = null;
                    return true;
                }

                return false;
            }
        }

        public bool TryGetSection(string name, [NotNullWhen(true)] out ISignalSection? section)
        {
            lock (_gate)
            {
                return _sections.TryGetValue(name, out section);
            }
        }

        public bool TryGetNode(string id, [NotNullWhen(true)] out ISignalNode? node)
        {
            lock (_gate)
            {
                return _nodes.TryGetValue(id, out node);
            }
        }

        public ISignalSection[] GetSortedSectionsSnapshot()
        {
            lock (_gate)
            {
                if (_sortedSections is null)
                {
                    if (_sections.Count == 0)
                    {
                        _sortedSections = Array.Empty<ISignalSection>();
                    }
                    else
                    {
                        var arr = new ISignalSection[_sections.Count];
                        _sections.Values.CopyTo(arr, 0);
                        Array.Sort(arr, static (a, b) => string.CompareOrdinal(a.Name, b.Name));
                        _sortedSections = arr;
                    }
                }

                return _sortedSections;
            }
        }

        public ISignalNode[] GetSortedNodesSnapshot()
        {
            lock (_gate)
            {
                if (_sortedNodes is null)
                {
                    if (_nodes.Count == 0)
                    {
                        _sortedNodes = Array.Empty<ISignalNode>();
                    }
                    else
                    {
                        var arr = new ISignalNode[_nodes.Count];
                        _nodes.Values.CopyTo(arr, 0);
                        Array.Sort(arr, static (a, b) => string.CompareOrdinal(a.Id, b.Id));
                        _sortedNodes = arr;
                    }
                }

                return _sortedNodes;
            }
        }

        public IReadOnlyList<SignalSectionSnapshot> CaptureSections()
        {
            var sections = GetSortedSectionsSnapshot();
            if (sections.Length == 0)
            {
                return Array.Empty<SignalSectionSnapshot>();
            }

            // Capture outside lock so user delegates never cause re-entrant deadlocks.
            var snapshots = new SignalSectionSnapshot[sections.Length];
            for (var i = 0; i < sections.Length; i++)
            {
                snapshots[i] = SignalSection.CaptureSafe(sections[i]);
            }

            return Array.AsReadOnly(snapshots);
        }

        public IReadOnlyList<SignalNodeSnapshot> CaptureNodes(
            SignalNodeKind? kind = null,
            string? prefix = null,
            bool enabledOnly = false
        )
        {
            var nodes = GetSortedNodesSnapshot();
            if (nodes.Length == 0)
            {
                return Array.Empty<SignalNodeSnapshot>();
            }

            var hasPrefix = !string.IsNullOrEmpty(prefix);
            var list = new List<SignalNodeSnapshot>(nodes.Length);
            for (var i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i];
                if (hasPrefix && !node.Id.StartsWith(prefix, StringComparison.Ordinal))
                {
                    continue;
                }

                var snap = SignalNode.CaptureSafe(node);
                if (kind.HasValue && snap.Kind != kind.Value)
                {
                    continue;
                }

                if (enabledOnly && !snap.IsEnabled)
                {
                    continue;
                }

                list.Add(snap);
            }

            return list.AsReadOnly();
        }

        public void Clear()
        {
            lock (_gate)
            {
                _sections.Clear();
                _nodes.Clear();
                _sortedSections = null;
                _sortedNodes = null;
            }
        }
    }
}
