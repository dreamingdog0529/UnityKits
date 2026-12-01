using System;

namespace SignalRouter.Contracts
{
    public enum PredicateEvaluationKind
    {
        Satisfied,

        False,

        Unevaluable,
    }

    public readonly struct PredicateEvaluationOutcome : IEquatable<PredicateEvaluationOutcome>
    {
        private readonly UnevaluableReason _reason;

        private PredicateEvaluationOutcome(PredicateEvaluationKind kind, UnevaluableReason reason)
        {
            Kind = kind;
            this._reason = reason;
        }

        public static PredicateEvaluationOutcome Satisfied =>
            new PredicateEvaluationOutcome(PredicateEvaluationKind.Satisfied, default);

        public static PredicateEvaluationOutcome False =>
            new PredicateEvaluationOutcome(PredicateEvaluationKind.False, default);

        public static PredicateEvaluationOutcome Unevaluable(UnevaluableReason reason)
        {
            if (reason.IsDefault)
            {
                throw new ArgumentException(
                    "An Unevaluable outcome requires a reason.",
                    nameof(reason)
                );
            }

            return new PredicateEvaluationOutcome(PredicateEvaluationKind.Unevaluable, reason);
        }

        public PredicateEvaluationKind Kind { get; }

        public UnevaluableReason Reason =>
            Kind == PredicateEvaluationKind.Unevaluable
                ? _reason
                : throw new InvalidOperationException(
                    "Only an Unevaluable outcome carries a reason."
                );

        public bool Equals(PredicateEvaluationOutcome other) =>
            Kind == other.Kind && _reason.Equals(other._reason);

        public override bool Equals(object? obj) =>
            obj is PredicateEvaluationOutcome other && Equals(other);

        public override int GetHashCode() =>
            ContractGrammar.CombineHashes((int)Kind, _reason.GetHashCode());

        public override string ToString() =>
            Kind == PredicateEvaluationKind.Unevaluable
                ? $"Unevaluable({_reason})"
                : Kind.ToString();

        public static bool operator ==(
            PredicateEvaluationOutcome left,
            PredicateEvaluationOutcome right
        ) => left.Equals(right);

        public static bool operator !=(
            PredicateEvaluationOutcome left,
            PredicateEvaluationOutcome right
        ) => !left.Equals(right);
    }
}
