using System.Linq;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

public sealed class FailureMatrixTests
{
    [Test]
    public void BeforeBaseBlobOrE1DurableRecordingAnswersOpenFailed()
    {
        var facts = new EvidenceFixture().Open().Build(baseSnapshotDurable: false);
        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.EqualTo(RecordingOutcome.OpenFailed));
    }

    [Test]
    public void AfterE2BeforeE3NoEffectOccurredAndSessionIsIncompleteOrInterrupted()
    {
        var interrupted = new EvidenceFixture().Open().Admit("r1").Build();
        var classification = EvidenceRules.ClassifyInteractions(interrupted)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.AdmittedOnly));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.OutcomeUnknown));
        Assert.That(EvidenceRules.ClassifySession(interrupted).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));

        var selfDeclaredComplete = new EvidenceFixture().Open().Admit("r1").Close().Build();
        Assert.That(EvidenceRules.ClassifySession(selfDeclaredComplete).Outcome, Is.Not.EqualTo(RecordingOutcome.Completed));
    }

    [Test]
    public void AfterE3BeforeE4OutcomeUnknownAndStrictReplayStopsBeforeThisEffect()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Build();

        var classification = EvidenceRules.ClassifyInteractions(facts)[0];
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.OutcomeUnknown));

        var hazard = EvidenceRules.ScanStaticReplayHazards(facts).Single();
        Assert.That(hazard.Kind, Is.EqualTo(StaticReplayHazardKind.OutcomeUnknownShape));
        Assert.That(hazard.Position, Is.EqualTo(new EvidenceFixture().Open().Admit("r1").Dispatch("r1").SequenceOfDispatch("r1")));
    }

    [Test]
    public void EffectDoneE4AppendFailsRecordingAloneFails()
    {
        var writable = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Close(RecordingCloseReason.Incomplete(OutcomeReason.SinkFault)).Build();
        Assert.That(EvidenceRules.ClassifySession(writable).Outcome, Is.EqualTo(RecordingOutcome.Incomplete(OutcomeReason.SinkFault)));

        var unwritable = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Build();
        Assert.That(EvidenceRules.ClassifySession(unwritable).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void AfterE4BeforeE7TerminalKnownButSessionInterrupted()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Terminal("r1", InteractionOutcome.Succeeded).Build();

        var classification = EvidenceRules.ClassifyInteractions(facts)[0];
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Succeeded));
        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void E7WriteFaultReaderInfersInterrupted()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Terminal("r1", InteractionOutcome.Succeeded).Build();

        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void PreEffectCancelIsReplayableWithPhaseBeforeEffect()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Terminal("r1", InteractionOutcome.Cancelled, cancellationPhase: CancellationPhase.BeforeEffect).Close().Build();

        var classification = EvidenceRules.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.TerminalWithoutEffect));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Cancelled));
        Assert.That(EvidenceRules.ScanStaticReplayHazards(facts), Is.Empty);
        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.EqualTo(RecordingOutcome.Completed));
    }

    [Test]
    public void MidEffectCancelIsIncomparableCancellationTimingAtThatEntry()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Terminal("r1", InteractionOutcome.Cancelled, cancellationPhase: CancellationPhase.DuringEffect).Build();

        var classification = EvidenceRules.ClassifyInteractions(facts)[0];
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Cancelled));

        var hazard = EvidenceRules.ScanStaticReplayHazards(facts).Single();
        Assert.That(hazard.Reason, Is.EqualTo(OutcomeReason.CancellationTiming));
    }

    [Test]
    public void ExternalMutationDuringActiveInteractionMarksContaminationAndStopsBeforeTheEffect()
    {
        var fixture = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Terminal("r1", InteractionOutcome.Succeeded);
        var facts = fixture.Barrier(2, fixture.LastSequence, "r1").Build();

        var classification = EvidenceRules.ClassifyInteractions(facts)[0];
        Assert.That(classification.Contaminated, Is.True);
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Succeeded), "outcome stays per the interaction's own evidence");
        Assert.That(classification.StrictReplayStopsBeforeEffect, Is.True);

        var terminatedFixture = new EvidenceFixture().Open().Admit("r2").Dispatch("r2").Terminal("r2", InteractionOutcome.Succeeded);
        var terminated = terminatedFixture.Barrier(2, terminatedFixture.LastSequence, "r2").Close(RecordingCloseReason.Incomplete(OutcomeReason.ExternalMutation)).Build();
        Assert.That(EvidenceRules.ClassifySession(terminated).Outcome, Is.EqualTo(RecordingOutcome.Incomplete(OutcomeReason.ExternalMutation)));
    }

    [Test]
    public void RuntimeCrashSessionInterruptedUnlessE7WasDurable()
    {
        var withoutClose = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Terminal("r1", InteractionOutcome.Succeeded).Build();
        Assert.That(EvidenceRules.ClassifySession(withoutClose).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));

        var withClose = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Terminal("r1", InteractionOutcome.Succeeded).Close().Build();
        Assert.That(EvidenceRules.ClassifySession(withClose).Outcome, Is.EqualTo(RecordingOutcome.Completed));
    }

    [Test]
    public void InstanceChangeClosesIncompleteInstanceChangedIfWritableElseInterrupted()
    {
        var writable = new EvidenceFixture().Open().Close(RecordingCloseReason.Incomplete(OutcomeReason.InstanceChanged)).Build();
        Assert.That(EvidenceRules.ClassifySession(writable).Outcome, Is.EqualTo(RecordingOutcome.Incomplete(OutcomeReason.InstanceChanged)));

        var unwritable = new EvidenceFixture().Open().Build();
        Assert.That(EvidenceRules.ClassifySession(unwritable).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void CapacityExhaustionBothColumnsCarryTheirReservedCodes()
    {
        Assert.That(OutcomeReason.CapacityExhausted.IsCanonical, Is.True);

        var sizeLimited = new EvidenceFixture().Open().Close(RecordingCloseReason.Incomplete(OutcomeReason.SizeLimit)).Build();
        Assert.That(EvidenceRules.ClassifySession(sizeLimited).Outcome, Is.EqualTo(RecordingOutcome.Incomplete(OutcomeReason.SizeLimit)));
    }
}
