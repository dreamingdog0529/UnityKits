using System;

namespace SignalRouter.Contracts
{
    public readonly struct ContinuationCommitment : IEquatable<ContinuationCommitment>
    {
        public ContinuationCommitment(int ordinal, SemanticFingerprint fingerprint)
        {
            if (ordinal < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(ordinal),
                    "Continuation ordinal must not be negative."
                );
            }

            if (fingerprint.IsDefault)
            {
                throw new ArgumentException(
                    "ContinuationCommitment requires a non-default fingerprint.",
                    nameof(fingerprint)
                );
            }

            Ordinal = ordinal;
            Fingerprint = fingerprint;
        }

        public int Ordinal { get; }

        public SemanticFingerprint Fingerprint { get; }

        public bool Equals(ContinuationCommitment other) =>
            Ordinal == other.Ordinal && Fingerprint.Equals(other.Fingerprint);

        public override bool Equals(object? obj) =>
            obj is ContinuationCommitment other && Equals(other);

        public override int GetHashCode() =>
            ContractGrammar.CombineHashes(Ordinal, Fingerprint.GetHashCode());

        public override string ToString() => $"#{Ordinal}";

        public static bool operator ==(ContinuationCommitment left, ContinuationCommitment right) =>
            left.Equals(right);

        public static bool operator !=(ContinuationCommitment left, ContinuationCommitment right) =>
            !left.Equals(right);
    }
}
