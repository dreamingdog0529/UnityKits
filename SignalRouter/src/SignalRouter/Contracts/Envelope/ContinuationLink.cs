using System;

namespace UnityKits.SignalRouter
{
    public readonly struct ContinuationLink : IEquatable<ContinuationLink>
    {
        public ContinuationLink(OperationId parentOperationId, int continuationOrdinal, Digest semanticDigest)
        {
            if (parentOperationId.IsDefault)
            {
                throw new ArgumentException("ContinuationLink requires a non-default parent OperationId.", nameof(parentOperationId));
            }

            if (continuationOrdinal < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(continuationOrdinal), "Continuation ordinal must not be negative.");
            }

            if (semanticDigest.IsDefault)
            {
                throw new ArgumentException("ContinuationLink requires a non-default semantic digest.", nameof(semanticDigest));
            }

            ParentOperationId = parentOperationId;
            ContinuationOrdinal = continuationOrdinal;
            SemanticDigest = semanticDigest;
        }

        public OperationId ParentOperationId { get; }

        public int ContinuationOrdinal { get; }

        public Digest SemanticDigest { get; }

        public bool IsDefault => ParentOperationId.IsDefault;

        public bool Equals(ContinuationLink other) => ParentOperationId.Equals(other.ParentOperationId) && ContinuationOrdinal == other.ContinuationOrdinal && SemanticDigest.Equals(other.SemanticDigest);

        public override bool Equals(object? obj) => obj is ContinuationLink other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(ParentOperationId.GetHashCode(), ContinuationOrdinal);
            return ContractGrammar.CombineHashes(hash, SemanticDigest.GetHashCode());
        }

        public override string ToString() => IsDefault ? "(default)" : $"{ParentOperationId}#{ContinuationOrdinal}";

        public static bool operator ==(ContinuationLink left, ContinuationLink right) => left.Equals(right);

        public static bool operator !=(ContinuationLink left, ContinuationLink right) => !left.Equals(right);
    }
}
