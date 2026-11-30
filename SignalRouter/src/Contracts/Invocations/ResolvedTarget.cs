using System;

namespace SignalRouter.Contracts
{
    public readonly struct ResolvedTarget : IEquatable<ResolvedTarget>
    {
        private readonly AuthorKey? authorKey;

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
            this.authorKey = authorKey;
        }

        public NodeRef Node { get; }

        public AuthorKey? AuthorKey => authorKey;

        public bool HasAuthorKey => authorKey.HasValue;

        public bool IsDefault => Node.IsDefault;

        public bool Equals(ResolvedTarget other) =>
            Node.Equals(other.Node) && Nullable.Equals(authorKey, other.authorKey);

        public override bool Equals(object? obj) => obj is ResolvedTarget other && Equals(other);

        public override int GetHashCode() =>
            ContractGrammar.CombineHashes(Node.GetHashCode(), authorKey?.GetHashCode() ?? 0);

        public override string ToString() =>
            IsDefault ? "(default)"
            : HasAuthorKey ? $"{Node}({authorKey})"
            : $"{Node}(keyless)";

        public static bool operator ==(ResolvedTarget left, ResolvedTarget right) =>
            left.Equals(right);

        public static bool operator !=(ResolvedTarget left, ResolvedTarget right) =>
            !left.Equals(right);
    }
}
