using System;

namespace UnityKits.SignalRouter
{
    public enum TargetReferenceKind
    {
        NodeId,

        AuthorKey,
    }

    public readonly struct TargetReference : IEquatable<TargetReference>
    {
        private readonly NodeId _node;
        private readonly string? _key;
        private readonly bool _initialized;

        private TargetReference(TargetReferenceKind kind, NodeId node, string? key)
        {
            Kind = kind;
            _node = node;
            _key = key;
            _initialized = true;
        }

        public TargetReferenceKind Kind { get; }

        public bool IsDefault => !_initialized;

        public static TargetReference ForNode(NodeId node)
        {
            if (node.IsDefault)
            {
                throw new ArgumentException("Target reference requires a non-default NodeId.", nameof(node));
            }

            return new TargetReference(TargetReferenceKind.NodeId, node, null);
        }

        public static TargetReference ForKey(string key)
        {
            return new TargetReference(TargetReferenceKind.AuthorKey, default, ContractGrammar.ValidateIdentifier(key, nameof(key)));
        }

        public NodeId Node => _initialized && Kind == TargetReferenceKind.NodeId ? _node : throw new InvalidOperationException("This target reference does not carry a NodeId.");

        public string Key => _initialized && Kind == TargetReferenceKind.AuthorKey ? _key! : throw new InvalidOperationException("This target reference does not carry an author key.");

        public bool Equals(TargetReference other) => _initialized == other._initialized && Kind == other.Kind && _node.Equals(other._node) && string.Equals(_key, other._key, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is TargetReference other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes((int)Kind, _node.GetHashCode());
            return ContractGrammar.CombineHashes(hash, _key == null ? 0 : StringComparer.Ordinal.GetHashCode(_key));
        }

        public override string ToString()
        {
            if (!_initialized)
            {
                return "(default)";
            }

            return Kind == TargetReferenceKind.NodeId ? $"node:{_node}" : $"key:{_key}";
        }

        public static bool operator ==(TargetReference left, TargetReference right) => left.Equals(right);

        public static bool operator !=(TargetReference left, TargetReference right) => !left.Equals(right);
    }
}
