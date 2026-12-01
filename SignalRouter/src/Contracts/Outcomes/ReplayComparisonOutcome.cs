using System;

namespace SignalRouter.Contracts
{
    public enum ReplayComparisonKind
    {
        Equal,

        Diverged,

        Incomparable,
    }

    public readonly struct ReplayComparisonOutcome : IEquatable<ReplayComparisonOutcome>
    {
        private readonly IncomparableReason _reason;

        private ReplayComparisonOutcome(ReplayComparisonKind kind, IncomparableReason reason)
        {
            Kind = kind;
            this._reason = reason;
        }

        public static ReplayComparisonOutcome Equal =>
            new ReplayComparisonOutcome(ReplayComparisonKind.Equal, default);

        public static ReplayComparisonOutcome Diverged =>
            new ReplayComparisonOutcome(ReplayComparisonKind.Diverged, default);

        public static ReplayComparisonOutcome Incomparable(IncomparableReason reason)
        {
            if (reason.IsDefault)
            {
                throw new ArgumentException(
                    "An Incomparable outcome requires a reason.",
                    nameof(reason)
                );
            }

            return new ReplayComparisonOutcome(ReplayComparisonKind.Incomparable, reason);
        }

        public ReplayComparisonKind Kind { get; }

        public IncomparableReason Reason =>
            Kind == ReplayComparisonKind.Incomparable
                ? _reason
                : throw new InvalidOperationException(
                    "Only an Incomparable outcome carries a reason."
                );

        public bool Equals(ReplayComparisonOutcome other) =>
            Kind == other.Kind && _reason.Equals(other._reason);

        public override bool Equals(object? obj) =>
            obj is ReplayComparisonOutcome other && Equals(other);

        public override int GetHashCode() =>
            ContractGrammar.CombineHashes((int)Kind, _reason.GetHashCode());

        public override string ToString() =>
            Kind == ReplayComparisonKind.Incomparable
                ? $"Incomparable({_reason})"
                : Kind.ToString();

        public static bool operator ==(
            ReplayComparisonOutcome left,
            ReplayComparisonOutcome right
        ) => left.Equals(right);

        public static bool operator !=(
            ReplayComparisonOutcome left,
            ReplayComparisonOutcome right
        ) => !left.Equals(right);
    }
}
