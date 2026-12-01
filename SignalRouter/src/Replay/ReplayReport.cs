using System;
using SignalRouter.Contracts;

namespace SignalRouter.Replay
{
    public enum ReplayMode
    {
        StrictSemantic = 0,

        ExactArtifact = 1,
    }

    public sealed class ReplayReport
    {
        private ReplayReport(
            ReplayComparisonOutcome outcome,
            EvidenceSequence? stoppedAt,
            ReplayStopKind? stopKind,
            string? detailCode,
            SemanticDiff? diff
        )
        {
            Outcome = outcome;
            StoppedAt = stoppedAt;
            StopKind = stopKind;
            DetailCode = detailCode;
            Diff = diff;
        }

        public ReplayComparisonOutcome Outcome { get; }

        public EvidenceSequence? StoppedAt { get; }

        public ReplayStopKind? StopKind { get; }

        public string? DetailCode { get; }

        public SemanticDiff? Diff { get; }

        internal static ReplayReport AllEqual() =>
            new ReplayReport(ReplayComparisonOutcome.Equal, null, null, null, null);

        internal static ReplayReport StoppedByPlan(PlannedStop stop) =>
            new ReplayReport(
                stop.Incomparability.HasValue
                    ? ReplayComparisonOutcome.Incomparable(stop.Incomparability.Value)
                    : ReplayComparisonOutcome.Equal,
                stop.Position,
                stop.Kind,
                null,
                null
            );

        internal static ReplayReport Diverged(
            EvidenceSequence position,
            string detailCode,
            SemanticDiff? diff
        ) =>
            new ReplayReport(
                ReplayComparisonOutcome.Diverged,
                position,
                null,
                ContractGrammar.ValidateCode(detailCode, nameof(detailCode)),
                diff
            );

        internal static ReplayReport Incomparable(
            EvidenceSequence position,
            IncomparableReason reason
        ) =>
            new ReplayReport(
                ReplayComparisonOutcome.Incomparable(reason),
                position,
                null,
                null,
                null
            );
    }
}
