using System;

namespace UnityKits.SignalRouter.Sessions.Comparison
{
    public enum ComparisonOutcomeKind
    {
        Equal,
        Diverged,
        Incomparable,
    }

    public sealed class ComparisonResult
    {
        private ComparisonResult(ComparisonOutcomeKind kind, SemanticDiff? diff, OutcomeReason? incomparableReason)
        {
            Kind = kind;
            Diff = diff;
            IncomparableReason = incomparableReason;
        }

        public ComparisonOutcomeKind Kind { get; }

        public bool IsEqual => Kind == ComparisonOutcomeKind.Equal;

        public SemanticDiff? Diff { get; }

        public OutcomeReason? IncomparableReason { get; }

        public static ComparisonResult Equal { get; } = new ComparisonResult(ComparisonOutcomeKind.Equal, null, null);

        public static ComparisonResult Diverged(SemanticDiff diff) => new ComparisonResult(ComparisonOutcomeKind.Diverged, diff ?? throw new ArgumentNullException(nameof(diff)), null);

        public static ComparisonResult Incomparable(OutcomeReason reason)
        {
            if (reason.IsDefault)
            {
                throw new ArgumentException("An incomparable comparison outcome requires a reason.", nameof(reason));
            }

            return new ComparisonResult(ComparisonOutcomeKind.Incomparable, null, reason);
        }
    }
}
