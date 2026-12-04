using System;

namespace UnityKits.SignalRouter
{
    public readonly struct ResolvedTarget : IEquatable<ResolvedTarget>
    {
        private readonly string? _authorKey;

        public ResolvedTarget(NodeId node, string? authorKey)
        {
            if (node.IsDefault)
            {
                throw new ArgumentException("ResolvedTarget requires a non-default NodeId.", nameof(node));
            }

            if (authorKey != null)
            {
                ContractGrammar.ValidateIdentifier(authorKey, nameof(authorKey));
            }

            Node = node;
            _authorKey = authorKey;
        }

        public NodeId Node { get; }

        public string? AuthorKey => _authorKey;

        public bool HasAuthorKey => _authorKey != null;

        public bool IsDefault => Node.IsDefault;

        public bool Equals(ResolvedTarget other) => Node.Equals(other.Node) && string.Equals(_authorKey, other._authorKey, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is ResolvedTarget other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(Node.GetHashCode(), _authorKey == null ? 0 : StringComparer.Ordinal.GetHashCode(_authorKey));

        public override string ToString() =>
            IsDefault ? "(default)"
            : HasAuthorKey ? $"{Node}({_authorKey})"
            : $"{Node}(keyless)";

        public static bool operator ==(ResolvedTarget left, ResolvedTarget right) => left.Equals(right);

        public static bool operator !=(ResolvedTarget left, ResolvedTarget right) => !left.Equals(right);
    }
}
