using System;

namespace SignalRouter.Contracts
{
    public enum TargetReferenceKind
    {
        NodeRef,

        AuthorKey,
    }

    public readonly struct TargetReference : IEquatable<TargetReference>
    {
        private readonly NodeRef _node;
        private readonly AuthorKey _key;
        private readonly bool _initialized;

        private TargetReference(TargetReferenceKind kind, NodeRef node, AuthorKey key)
        {
            Kind = kind;
            this._node = node;
            this._key = key;
            _initialized = true;
        }

        public TargetReferenceKind Kind { get; }

        public bool IsDefault => !_initialized;

        public static TargetReference ForNode(NodeRef node)
        {
            if (node.IsDefault)
            {
                throw new ArgumentException(
                    "Target reference requires a non-default NodeRef.",
                    nameof(node)
                );
            }

            return new TargetReference(TargetReferenceKind.NodeRef, node, default);
        }

        public static TargetReference ForKey(AuthorKey key)
        {
            if (key.IsDefault)
            {
                throw new ArgumentException(
                    "Target reference requires a non-default AuthorKey.",
                    nameof(key)
                );
            }

            return new TargetReference(TargetReferenceKind.AuthorKey, default, key);
        }

        public NodeRef Node =>
            _initialized && Kind == TargetReferenceKind.NodeRef
                ? _node
                : throw new InvalidOperationException(
                    "This target reference does not carry a NodeRef."
                );

        public AuthorKey Key =>
            _initialized && Kind == TargetReferenceKind.AuthorKey
                ? _key
                : throw new InvalidOperationException(
                    "This target reference does not carry an AuthorKey."
                );

        public bool Equals(TargetReference other) =>
            _initialized == other._initialized
            && Kind == other.Kind
            && _node.Equals(other._node)
            && _key.Equals(other._key);

        public override bool Equals(object? obj) => obj is TargetReference other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes((int)Kind, _node.GetHashCode());
            return ContractGrammar.CombineHashes(hash, _key.GetHashCode());
        }

        public override string ToString()
        {
            if (!_initialized)
            {
                return "(default)";
            }

            return Kind == TargetReferenceKind.NodeRef ? $"node:{_node}" : $"key:{_key}";
        }

        public static bool operator ==(TargetReference left, TargetReference right) =>
            left.Equals(right);

        public static bool operator !=(TargetReference left, TargetReference right) =>
            !left.Equals(right);
    }
}
