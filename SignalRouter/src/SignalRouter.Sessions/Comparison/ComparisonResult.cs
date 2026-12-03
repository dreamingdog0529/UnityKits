using System;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Comparison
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

        public static ComparisonResult Equal { get; } = new ComparisonResult(ReplayComparisonOutcome.Equal, null);

        public static ComparisonResult Diverged(SemanticDiff diff) => new ComparisonResult(ReplayComparisonOutcome.Diverged, diff ?? throw new ArgumentNullException(nameof(diff)));

        public static ComparisonResult Incomparable(OutcomeReason reason) => new ComparisonResult(ReplayComparisonOutcome.Incomparable(reason), null);
    }
}
