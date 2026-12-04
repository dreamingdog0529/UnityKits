using System;

namespace UnityKits.SignalRouter
{
    public readonly struct PendingContinuation : IEquatable<PendingContinuation>
    {
        public PendingContinuation(int ordinal, Digest semanticDigest)
        {
            if (ordinal < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(ordinal), "Continuation ordinal must not be negative.");
            }

            if (semanticDigest.IsDefault)
            {
                throw new ArgumentException("PendingContinuation requires a non-default semantic digest.", nameof(semanticDigest));
            }

            Ordinal = ordinal;
            SemanticDigest = semanticDigest;
        }

        public int Ordinal { get; }

        public Digest SemanticDigest { get; }

        public bool Equals(PendingContinuation other) => Ordinal == other.Ordinal && SemanticDigest.Equals(other.SemanticDigest);

        public override bool Equals(object? obj) => obj is PendingContinuation other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(Ordinal, SemanticDigest.GetHashCode());

        public override string ToString() => $"#{Ordinal}";

        public static bool operator ==(PendingContinuation left, PendingContinuation right) => left.Equals(right);

        public static bool operator !=(PendingContinuation left, PendingContinuation right) => !left.Equals(right);
    }
}
