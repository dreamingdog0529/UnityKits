using System;
using System.Collections.Generic;

namespace UnityKits.SignalRouter
{
    public sealed class SignalKernelOptions
    {
        public string ApplicationName { get; set; } = "default";

        public int HistoryCapacity { get; set; } = 256;

        public int MaxConcurrentSideEffects { get; set; } = 1;

        public IStateCodec StateCodec { get; set; } = CanonicalStateCodec.Instance;
    }

    public sealed class CapabilityBuilder
    {
        private readonly List<CapabilityParameter> _parameters = new List<CapabilityParameter>();
        private StatePredicate? _precondition;
        private StatePredicate? _postcondition;

        public CapabilityBuilder AddParameter(string name, StateFieldKind kind, bool required = true)
        {
            _parameters.Add(new CapabilityParameter(name, kind, required));
            return this;
        }

        public CapabilityBuilder RequirePrecondition(StatePredicate predicate)
        {
            _precondition = predicate ?? throw new ArgumentNullException(nameof(predicate));
            return this;
        }

        public CapabilityBuilder RequirePostcondition(StatePredicate predicate)
        {
            _postcondition = predicate ?? throw new ArgumentNullException(nameof(predicate));
            return this;
        }

        internal CapabilityDescriptor Build(string name) => new CapabilityDescriptor(name, _parameters, _precondition, _postcondition);
    }

    public sealed class NodeBuilder
    {
        private readonly List<CapabilityDescriptor> _capabilities = new List<CapabilityDescriptor>();
        private readonly Dictionary<string, string> _attributes = new Dictionary<string, string>(StringComparer.Ordinal);

        public NodeBuilder WithAttribute(string key, string value)
        {
            _attributes[Guard.Name(key, nameof(key))] = value ?? throw new ArgumentNullException(nameof(value));
            return this;
        }

        public NodeBuilder AddCapability(string name, Action<CapabilityBuilder>? configure = null)
        {
            Guard.Name(name, nameof(name));
            var builder = new CapabilityBuilder();
            configure?.Invoke(builder);
            _capabilities.Add(builder.Build(name));
            return this;
        }

        internal NodeDescriptor Build(string nodeId) => new NodeDescriptor(nodeId, _capabilities, _attributes);
    }

    public sealed class StateDocumentBuilder
    {
        private readonly List<CapabilityParameter> _fields = new List<CapabilityParameter>();

        public StateDocumentBuilder AddBoolean(string name, bool required = true) => Add(name, StateFieldKind.Boolean, required);

        public StateDocumentBuilder AddInt32(string name, bool required = true) => Add(name, StateFieldKind.Int32, required);

        public StateDocumentBuilder AddInt64(string name, bool required = true) => Add(name, StateFieldKind.Int64, required);

        public StateDocumentBuilder AddDouble(string name, bool required = true) => Add(name, StateFieldKind.Double, required);

        public StateDocumentBuilder AddString(string name, bool required = true) => Add(name, StateFieldKind.String, required);

        private StateDocumentBuilder Add(string name, StateFieldKind kind, bool required)
        {
            _fields.Add(new CapabilityParameter(name, kind, required));
            return this;
        }

        internal StateDocumentSchema Build(string documentId) => new StateDocumentSchema(documentId, new List<CapabilityParameter>(_fields));
    }

    public sealed class SignalKernelBuilder
    {
        private readonly List<NodeDescriptor> _nodes = new List<NodeDescriptor>();
        private readonly List<StateDocumentSchema> _documents = new List<StateDocumentSchema>();

        public SignalKernelOptions Options { get; } = new SignalKernelOptions();

        public SignalKernelBuilder Configure(Action<SignalKernelOptions> configure)
        {
            if (configure == null)
                throw new ArgumentNullException(nameof(configure));
            configure(Options);
            return this;
        }

        public SignalKernelBuilder AddNode(string nodeId, Action<NodeBuilder> configure)
        {
            Guard.Name(nodeId, nameof(nodeId));
            if (configure == null)
                throw new ArgumentNullException(nameof(configure));
            var builder = new NodeBuilder();
            configure(builder);
            _nodes.Add(builder.Build(nodeId));
            return this;
        }

        public SignalKernelBuilder AddInvokeNode(string nodeId)
        {
            Guard.Name(nodeId, nameof(nodeId));
            _nodes.Add(new NodeDescriptor(nodeId, new[] { new CapabilityDescriptor("invoke") }));
            return this;
        }

        public SignalKernelBuilder AddStateDocument(string documentId, Action<StateDocumentBuilder> configure)
        {
            Guard.Name(documentId, nameof(documentId));
            if (configure == null)
                throw new ArgumentNullException(nameof(configure));
            var builder = new StateDocumentBuilder();
            configure(builder);
            _documents.Add(builder.Build(documentId));
            return this;
        }

        public SignalKernel Build() => new SignalKernel(Options, _nodes, _documents);
    }
}
