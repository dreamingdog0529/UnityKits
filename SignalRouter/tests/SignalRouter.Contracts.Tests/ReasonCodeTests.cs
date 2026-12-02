using System;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Contracts.Tests;

public sealed class ReasonCodeTests
{
    [Test]
    public void TheUnifiedVocabularyReservesExactlyTheSpecCodes()
    {
        var codes = new[] { (OutcomeReason.RequestIdConflict, "RequestIdConflict"), (OutcomeReason.CapacityExhausted, "CapacityExhausted"), (OutcomeReason.ReentrantDispatch, "ReentrantDispatch"), (OutcomeReason.TargetNotFound, "TargetNotFound"), (OutcomeReason.CapabilityUnavailable, "CapabilityUnavailable"), (OutcomeReason.PreconditionFailed, "PreconditionFailed"), (OutcomeReason.IncarnationMismatch, "IncarnationMismatch"), (OutcomeReason.UnkeyedTarget, "UnkeyedTarget"), (OutcomeReason.SizeLimit, "SizeLimit"), (OutcomeReason.ExternalMutation, "ExternalMutation"), (OutcomeReason.SinkFault, "SinkFault"), (OutcomeReason.ContractChanged, "ContractChanged"), (OutcomeReason.IncarnationChanged, "IncarnationChanged"), (OutcomeReason.Redacted, "Redacted"), (OutcomeReason.OutOfScope, "OutOfScope"), (OutcomeReason.Incompleteness, "Incompleteness"), (OutcomeReason.UnsupportedContract, "UnsupportedContract"), (OutcomeReason.SourceUnavailable, "SourceUnavailable"), (OutcomeReason.Stale, "Stale"), (OutcomeReason.UnsupportedProfileVersion, "UnsupportedProfileVersion"), (OutcomeReason.UnknownMandatoryExtension, "UnknownMandatoryExtension"), (OutcomeReason.MissingMigration, "MissingMigration"), (OutcomeReason.Contamination, "Contamination"), (OutcomeReason.CancellationTiming, "CancellationTiming"), (OutcomeReason.TemporalPredicate, "TemporalPredicate"), (OutcomeReason.PredicateFault, "PredicateFault"), (OutcomeReason.CompletionPostconditionNotSatisfied, "CompletionPostconditionNotSatisfied"), (OutcomeReason.EvidenceUnavailable, "EvidenceUnavailable") };

        foreach (var (reason, code) in codes)
        {
            Assert.That(reason.Value, Is.EqualTo(code));
            Assert.That(reason.IsCanonical, Is.True, code);
        }
    }

    [Test]
    public void OneReasonTypeServesEveryOutcomeKind()
    {
        Assert.That(QueryAnswer.Rejected(OutcomeReason.TargetNotFound).RejectionReason, Is.EqualTo(OutcomeReason.TargetNotFound));
        Assert.That(RecordingOutcome.Incomplete(OutcomeReason.SizeLimit).Reason, Is.EqualTo(OutcomeReason.SizeLimit));
        Assert.That(PredicateEvaluationOutcome.Unevaluable(OutcomeReason.Redacted).Reason, Is.EqualTo(OutcomeReason.Redacted));
        Assert.That(ReplayComparisonOutcome.Incomparable(OutcomeReason.Contamination).Reason, Is.EqualTo(OutcomeReason.Contamination));
    }

    [Test]
    public void TheVocabularyIsOpenButGrammarBounded()
    {
        var unknown = new OutcomeReason("SomeFutureCode");
        Assert.That(unknown.IsCanonical, Is.False);
        Assert.That(unknown.Value, Is.EqualTo("SomeFutureCode"));
        Assert.That(new OutcomeReason("AppSpecificFault").IsCanonical, Is.False);
        AssertEx.Throws<ArgumentException>(() => _ = new OutcomeReason("has space"));
        AssertEx.Throws<ArgumentException>(() => _ = new OutcomeReason(""));
    }
}
