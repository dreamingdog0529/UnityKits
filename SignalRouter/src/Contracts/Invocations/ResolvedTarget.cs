using System;

namespace SignalRouter.Contracts
{
    public readonly struct ResolvedTarget : IEquatable<ResolvedTarget>
    {
        private readonly AuthorKey? _authorKey;

        public ResolvedTarget(NodeRef node, AuthorKey? authorKey)
        {
            if (node.IsDefault)
            {
                throw new ArgumentException(
                    "ResolvedTarget requires a non-default NodeRef.",
                    nameof(node)
                );
            }

            if (authorKey.HasValue && authorKey.Value.IsDefault)
            {
                throw new ArgumentException(
                    "A present AuthorKey must be non-default.",
                    nameof(authorKey)
                );
            }

            Node = node;
            this._authorKey = authorKey;
        }

        public NodeRef Node { get; }

        public AuthorKey? AuthorKey => _authorKey;

        public bool HasAuthorKey => _authorKey.HasValue;

        public bool IsDefault => Node.IsDefault;

        public bool Equals(ResolvedTarget other) =>
            Node.Equals(other.Node) && Nullable.Equals(_authorKey, other._authorKey);

        public override bool Equals(object? obj) => obj is ResolvedTarget other && Equals(other);

        public override int GetHashCode() =>
            ContractGrammar.CombineHashes(Node.GetHashCode(), _authorKey?.GetHashCode() ?? 0);

        public override string ToString() =>
            IsDefault ? "(default)"
            : HasAuthorKey ? $"{Node}({_authorKey})"
            : $"{Node}(keyless)";

        public static bool operator ==(ResolvedTarget left, ResolvedTarget right) =>
            left.Equals(right);

        public static bool operator !=(ResolvedTarget left, ResolvedTarget right) =>
            !left.Equals(right);
    }
}
