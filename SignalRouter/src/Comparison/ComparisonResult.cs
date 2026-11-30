using System;
using SignalRouter.Contracts;

namespace SignalRouter.Comparison
{
    public sealed class ComparisonResult
    {
        private ComparisonResult(ReplayComparisonOutcome outcome, SemanticDiff? diff)
        {
            Outcome = outcome;
            Diff = diff;
        }

        public ReplayComparisonOutcome Outcome { get; }

        public SemanticDiff? Diff { get; }

        public static ComparisonResult Equal { get; } =
            new ComparisonResult(ReplayComparisonOutcome.Equal, null);

        public static ComparisonResult Diverged(SemanticDiff diff) =>
            new ComparisonResult(
                ReplayComparisonOutcome.Diverged,
                diff ?? throw new ArgumentNullException(nameof(diff))
            );

        public static ComparisonResult Incomparable(IncomparableReason reason) =>
            new ComparisonResult(ReplayComparisonOutcome.Incomparable(reason), null);
    }
}
