using System;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.Sessions.Replay
{
    public enum ReplayStatus
    {
        Matched,
        Mismatched,
        Refused,
    }

    public sealed class ReplayReport
    {
        private ReplayReport(ReplayStatus status, ReplayRefusal? refusal, ReplayVerificationResult verification, ComparisonResult? comparison, ReplayStopKind? stopKind, long? stoppedAt, string? detailCode)
        {
            Status = status;
            Refusal = refusal;
            Verification = verification;
            Comparison = comparison;
            StopKind = stopKind;
            StoppedAt = stoppedAt;
            DetailCode = detailCode;
        }

        public ReplayStatus Status { get; }

        public ReplayRefusal? Refusal { get; }

        public ReplayVerificationResult Verification { get; }

        public ComparisonResult? Comparison { get; }

        public SemanticDiff? Diff => Comparison?.Diff;

        public ReplayStopKind? StopKind { get; }

        public long? StoppedAt { get; }

        public string? DetailCode { get; }

        internal static ReplayReport Matched(ReplayVerificationResult verification) => new ReplayReport(ReplayStatus.Matched, null, verification, ComparisonResult.Equal, null, null, null);

        internal static ReplayReport Mismatched(ReplayVerificationResult verification, SemanticDiff diff, long? at = null) => new ReplayReport(ReplayStatus.Mismatched, null, verification, ComparisonResult.Diverged(diff), null, at, null);

        internal static ReplayReport Incomparable(ReplayVerificationResult verification, OutcomeReason reason, ReplayStopKind? stopKind = null, long? stoppedAt = null, string? detailCode = null) => new ReplayReport(ReplayStatus.Refused, null, verification, ComparisonResult.Incomparable(reason), stopKind, stoppedAt, detailCode);

        internal static ReplayReport RefusedReport(ReplayRefusal refusal, ReplayVerificationResult verification, string? detailCode = null) => new ReplayReport(ReplayStatus.Refused, refusal, verification, null, null, null, detailCode ?? refusal.Code);

        internal static ReplayReport StoppedByPlan(ReplayVerificationResult verification, PlannedStop stop)
        {
            var reason = stop.Kind switch
            {
                ReplayStopKind.Contamination => OutcomeReason.Contamination,
                ReplayStopKind.CancellationTiming => OutcomeReason.CancellationTiming,
                ReplayStopKind.WaitTiming => OutcomeReason.TemporalPredicate,
                ReplayStopKind.PredicateFault => OutcomeReason.PredicateFault,
                ReplayStopKind.RecordedUnevaluable => OutcomeReason.Incomplete,
                ReplayStopKind.SecretUnresolvable => OutcomeReason.Redacted,
                _ => OutcomeReason.Incomplete,
            };
            return new ReplayReport(ReplayStatus.Refused, null, verification, ComparisonResult.Incomparable(reason), stop.Kind, stop.Position, stop.DetailCode);
        }
    }
}
