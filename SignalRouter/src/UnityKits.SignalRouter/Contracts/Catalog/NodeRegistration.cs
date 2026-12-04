using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public readonly struct NodeRole : IEquatable<NodeRole>
    {
        private readonly string? _value;

        public NodeRole(string value)
        {
            _value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        public static NodeRole Button => new NodeRole("button");

        public static NodeRole Textbox => new NodeRole("textbox");

        public static NodeRole List => new NodeRole("list");

        public static NodeRole ListItem => new NodeRole("listitem");

        public static NodeRole Container => new NodeRole("container");

        public bool IsDefault => _value == null;

        public string Value => _value ?? throw new InvalidOperationException("A default NodeRole carries no value.");

        public bool Equals(NodeRole other) => string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is NodeRole other && Equals(other);

        public override int GetHashCode() => _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(NodeRole left, NodeRole right) => left.Equals(right);

        public static bool operator !=(NodeRole left, NodeRole right) => !left.Equals(right);
    }

    public readonly struct NodeAttribute : IEquatable<NodeAttribute>
    {
        public NodeAttribute(string name, FieldValue value, Sensitivity sensitivity = Sensitivity.Standard)
        {
            Name = ContractGrammar.ValidateIdentifier(name, nameof(name));
            if (value.IsDefault)
            {
                throw new ArgumentException("Attribute requires a non-default value.", nameof(value));
            }

            Value = value;
            Sensitivity = sensitivity;
        }

        public string Name { get; }

        public FieldValue Value { get; }

        public Sensitivity Sensitivity { get; }

        public bool Equals(NodeAttribute other) => string.Equals(Name, other.Name, StringComparison.Ordinal) && Value.Equals(other.Value) && Sensitivity == other.Sensitivity;

        public override bool Equals(object? obj) => obj is NodeAttribute other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(Name), Value.GetHashCode());
            return ContractGrammar.CombineHashes(hash, (int)Sensitivity);
        }

        public static bool operator ==(NodeAttribute left, NodeAttribute right) => left.Equals(right);

        public static bool operator !=(NodeAttribute left, NodeAttribute right) => !left.Equals(right);
    }

    public readonly struct CapabilityDeclaration : IEquatable<CapabilityDeclaration>
    {
        public CapabilityDeclaration(CapabilityId capability, bool initiallyAvailable = true)
        {
            if (capability.IsDefault)
            {
                throw new ArgumentException("Declaration requires a non-default capability.", nameof(capability));
            }

            Capability = capability;
            InitiallyAvailable = initiallyAvailable;
        }

        public CapabilityId Capability { get; }

        public bool InitiallyAvailable { get; }

        public bool Equals(CapabilityDeclaration other) => Capability.Equals(other.Capability) && InitiallyAvailable == other.InitiallyAvailable;

        public override bool Equals(object? obj) => obj is CapabilityDeclaration other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(Capability.GetHashCode(), InitiallyAvailable ? 1 : 0);

        public static bool operator ==(CapabilityDeclaration left, CapabilityDeclaration right) => left.Equals(right);

        public static bool operator !=(CapabilityDeclaration left, CapabilityDeclaration right) => !left.Equals(right);
    }

    public sealed class NodeDescriptor
    {
        public NodeDescriptor(NodeId id, IEnumerable<CapabilityId> capabilities, NodeRole? role = null, NodeId? parent = null, IEnumerable<NodeAttribute>? attributes = null, ExposurePolicy? exposure = null)
        {
            if (id.IsDefault)
            {
                throw new ArgumentException("NodeDescriptor requires a non-default NodeId.", nameof(id));
            }

            if (capabilities == null)
            {
                throw new ArgumentNullException(nameof(capabilities));
            }

            if (parent.HasValue && parent.Value.IsDefault)
            {
                throw new ArgumentException("A present parent NodeId must be non-default.", nameof(parent));
            }

            var declarations = ImmutableArray.CreateBuilder<CapabilityDeclaration>();
            var seen = new HashSet<CapabilityId>();
            foreach (var capability in capabilities)
            {
                if (capability.IsDefault)
                {
                    throw new ArgumentException("Capabilities must be non-default.", nameof(capabilities));
                }

                if (!seen.Add(capability))
                {
                    throw new ArgumentException("Capabilities must be unique per node.", nameof(capabilities));
                }

                declarations.Add(new CapabilityDeclaration(capability, initiallyAvailable: true));
            }

            var attrBuilder = ImmutableArray.CreateBuilder<NodeAttribute>();
            if (attributes != null)
            {
                var seenAttributes = new HashSet<string>(StringComparer.Ordinal);
                foreach (var attribute in attributes)
                {
                    if (!seenAttributes.Add(attribute.Name))
                    {
                        throw new ArgumentException("Attribute names must be unique.", nameof(attributes));
                    }

                    attrBuilder.Add(attribute);
                }
            }

            Id = id;
            Role = role ?? NodeRole.Button;
            if (Role.IsDefault)
            {
                throw new ArgumentException("Role must be non-default.", nameof(role));
            }

            Parent = parent;
            Attributes = attrBuilder.ToImmutable();
            Capabilities = declarations.ToImmutable();
            Exposure = exposure ?? ExposurePolicy.Default;
        }

        public NodeId Id { get; }

        public NodeRole Role { get; }

        public NodeId? Parent { get; }

        public ImmutableArray<NodeAttribute> Attributes { get; }

        public ImmutableArray<CapabilityDeclaration> Capabilities { get; }

        public ExposurePolicy Exposure { get; }

        internal NodeRegistration ToRegistration() => new NodeRegistration(Id.Value, Role, Parent?.Value, Attributes, Capabilities, Exposure, explicitNodeId: Id);
    }

    public sealed class NodeRegistration
    {
        public NodeRegistration(string? authorKey, NodeRole role, string? parent, ImmutableArray<NodeAttribute> attributes, ImmutableArray<CapabilityDeclaration> capabilities, ExposurePolicy? exposure = null)
            : this(authorKey, role, parent, attributes, capabilities, exposure, explicitNodeId: null) { }

        internal NodeRegistration(string? authorKey, NodeRole role, string? parent, ImmutableArray<NodeAttribute> attributes, ImmutableArray<CapabilityDeclaration> capabilities, ExposurePolicy? exposure, NodeId? explicitNodeId)
        {
            if (authorKey != null)
            {
                ContractGrammar.ValidateIdentifier(authorKey, nameof(authorKey));
            }

            if (role.IsDefault)
            {
                throw new ArgumentException("Registration requires a non-default role.", nameof(role));
            }

            if (parent != null)
            {
                ContractGrammar.ValidateIdentifier(parent, nameof(parent));
            }

            var attributeNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var attribute in attributes)
            {
                if (!attributeNames.Add(attribute.Name))
                {
                    throw new ArgumentException("Attribute names must be unique.", nameof(attributes));
                }
            }

            var capabilityIds = new HashSet<CapabilityId>();
            foreach (var capability in capabilities)
            {
                if (!capabilityIds.Add(capability.Capability))
                {
                    throw new ArgumentException("Capabilities must be unique per node.", nameof(capabilities));
                }
            }

            AuthorKey = authorKey;
            Role = role;
            Parent = parent;
            Attributes = attributes;
            Capabilities = capabilities;
            Exposure = exposure ?? ExposurePolicy.Default;
            ExplicitNodeId = explicitNodeId;
        }

        public string? AuthorKey { get; }

        public NodeRole Role { get; }

        public string? Parent { get; }

        public ImmutableArray<NodeAttribute> Attributes { get; }

        public ImmutableArray<CapabilityDeclaration> Capabilities { get; }

        public ExposurePolicy Exposure { get; }

        internal NodeId? ExplicitNodeId { get; }
    }
}
