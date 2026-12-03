using System;
using System.Collections.Generic;

namespace UnityKits.SignalRouter
{
    internal static class Guard
    {
        internal static string Name(string value, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("The name must not be null or blank.", parameterName);
            return value;
        }

        internal static IReadOnlyDictionary<string, StateValue> CopyValues(IReadOnlyDictionary<string, StateValue>? source)
        {
            var copy = new Dictionary<string, StateValue>(StringComparer.Ordinal);
            if (source != null)
            {
                foreach (var pair in source)
                    copy[pair.Key] = pair.Value;
            }

            return copy;
        }
    }

    public sealed class CapabilityParameter
    {
        public CapabilityParameter(string name, StateFieldKind kind, bool required = true)
        {
            Name = Guard.Name(name, nameof(name));
            Kind = kind;
            Required = required;
        }

        public string Name { get; }

        public StateFieldKind Kind { get; }

        public bool Required { get; }
    }

    public sealed class CapabilityDescriptor
    {
        public CapabilityDescriptor(string name, IReadOnlyList<CapabilityParameter>? parameters = null, StatePredicate? precondition = null, StatePredicate? postcondition = null)
        {
            Name = Guard.Name(name, nameof(name));
            Parameters = parameters == null ? (IReadOnlyList<CapabilityParameter>)Array.Empty<CapabilityParameter>() : new List<CapabilityParameter>(parameters);
            Precondition = precondition;
            Postcondition = postcondition;
        }

        public string Name { get; }

        public IReadOnlyList<CapabilityParameter> Parameters { get; }

        public StatePredicate? Precondition { get; }

        public StatePredicate? Postcondition { get; }

        internal string? ValidateArguments(IReadOnlyDictionary<string, StateValue> arguments)
        {
            foreach (var parameter in Parameters)
            {
                if (!arguments.TryGetValue(parameter.Name, out var value))
                {
                    if (parameter.Required)
                        return "Missing required argument '" + parameter.Name + "'.";
                }
                else if (value.Kind != parameter.Kind)
                {
                    return "Argument '" + parameter.Name + "' must be " + parameter.Kind + " but was " + value.Kind + ".";
                }
            }

            return null;
        }
    }

    public sealed class NodeDescriptor
    {
        public NodeDescriptor(string nodeId, IReadOnlyList<CapabilityDescriptor>? capabilities = null, IReadOnlyDictionary<string, string>? attributes = null)
        {
            NodeId = Guard.Name(nodeId, nameof(nodeId));
            Capabilities = capabilities == null ? (IReadOnlyList<CapabilityDescriptor>)Array.Empty<CapabilityDescriptor>() : new List<CapabilityDescriptor>(capabilities);
            var copy = new Dictionary<string, string>(StringComparer.Ordinal);
            if (attributes != null)
            {
                foreach (var pair in attributes)
                    copy[pair.Key] = pair.Value;
            }

            Attributes = copy;
        }

        public string NodeId { get; }

        public IReadOnlyList<CapabilityDescriptor> Capabilities { get; }

        public IReadOnlyDictionary<string, string> Attributes { get; }

        public CapabilityDescriptor? FindCapability(string name)
        {
            foreach (var capability in Capabilities)
            {
                if (string.Equals(capability.Name, name, StringComparison.Ordinal))
                    return capability;
            }

            return null;
        }
    }

    public sealed class StateDocumentSchema
    {
        internal StateDocumentSchema(string documentId, IReadOnlyList<CapabilityParameter> fields)
        {
            DocumentId = documentId;
            Fields = fields;
        }

        public string DocumentId { get; }

        public IReadOnlyList<CapabilityParameter> Fields { get; }

        internal CapabilityParameter? FindField(string name)
        {
            foreach (var field in Fields)
            {
                if (string.Equals(field.Name, name, StringComparison.Ordinal))
                    return field;
            }

            return null;
        }
    }

    public sealed class NodeCatalog
    {
        private readonly Dictionary<string, NodeDescriptor> _nodes = new Dictionary<string, NodeDescriptor>(StringComparer.Ordinal);
        private readonly SignalKernel _kernel;

        internal NodeCatalog(SignalKernel kernel, IEnumerable<NodeDescriptor> initial)
        {
            _kernel = kernel;
            if (initial != null)
            {
                foreach (var node in initial)
                {
                    if (_nodes.ContainsKey(node.NodeId))
                        throw new ArgumentException("Duplicate node id '" + node.NodeId + "'.");
                    _nodes[node.NodeId] = node;
                }
            }
        }

        public IReadOnlyList<NodeDescriptor> All
        {
            get
            {
                var list = new List<NodeDescriptor>(_nodes.Values);
                list.Sort((a, b) => string.CompareOrdinal(a.NodeId, b.NodeId));
                return list;
            }
        }

        public bool TryGet(string nodeId, out NodeDescriptor descriptor) => _nodes.TryGetValue(nodeId ?? string.Empty, out descriptor!);

        public NodeDescriptor Get(string nodeId)
        {
            if (TryGet(nodeId, out var descriptor))
                return descriptor;
            throw new KeyNotFoundException("Unknown node '" + nodeId + "'.");
        }

        public IDisposable Register(NodeDescriptor descriptor)
        {
            if (descriptor == null)
                throw new ArgumentNullException(nameof(descriptor));
            if (_nodes.ContainsKey(descriptor.NodeId))
                throw new ArgumentException("Duplicate node id '" + descriptor.NodeId + "'.");
            _nodes[descriptor.NodeId] = descriptor;
            _kernel.NotifyTopologyChanged("registered:" + descriptor.NodeId);
            return new Registration(this, descriptor.NodeId);
        }

        private sealed class Registration : IDisposable
        {
            private NodeCatalog? _catalog;
            private readonly string _nodeId;

            internal Registration(NodeCatalog catalog, string nodeId)
            {
                _catalog = catalog;
                _nodeId = nodeId;
            }

            public void Dispose()
            {
                var catalog = _catalog;
                if (catalog == null)
                    return;
                _catalog = null;
                catalog._nodes.Remove(_nodeId);
                catalog._kernel.NotifyTopologyChanged("unregistered:" + _nodeId);
            }
        }
    }
}
