using System.Linq;
using NUnit.Framework;

namespace SignalRouter.Contracts.Tests;

public sealed class FailureMatrixTests
{
    [Test]
    public void BeforeBaseBlobOrE1DurableRecordingAnswersOpenFailed()
    {
        var facts = new EvidenceFixture().Open().Build(baseSnapshotDurable: false);
        Assert.That(EvidenceSemantics.ClassifyArtifact(facts).Outcome, Is.EqualTo(RecordingOutcome.OpenFailed));
    }

    [Test]
    public void AfterE2BeforeE3NoEffectOccurredAndArtifactIsIncompleteOrInterrupted()
    {
        var interrupted = new EvidenceFixture().Open().Admit("r1").Build();
        var classification = EvidenceSemantics.ClassifyInteractions(interrupted)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.AdmittedOnly));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.OutcomeUnknown));
        Assert.That(EvidenceSemantics.ClassifyArtifact(interrupted).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));

        var selfDeclaredComplete = new EvidenceFixture().Open().Admit("r1").Close().Build();
        Assert.That(EvidenceSemantics.ClassifyArtifact(selfDeclaredComplete).Outcome, Is.Not.EqualTo(RecordingOutcome.Completed));
    }

    [Test]
    public void AfterE3BeforeE4OutcomeUnknownAndStrictReplayStopsBeforeThisEffect()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Permit("r1").Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.OutcomeUnknown));

        var hazard = EvidenceSemantics.ScanStaticReplayHazards(facts).Single();
        Assert.That(hazard.Kind, Is.EqualTo(StaticReplayHazardKind.OutcomeUnknownShape));
        Assert.That(hazard.Position, Is.EqualTo(new EvidenceFixture().Open().Admit("r1").Permit("r1").SequenceOfPermit("r1")));
    }

    [Test]
    public void EffectDoneE4AppendFailsRecordingAloneFails()
    {
        var writable = new EvidenceFixture().Open().Admit("r1").Permit("r1").Close(RecordingCloseReason.Incomplete(IncompleteReason.SinkFault)).Build();
        Assert.That(EvidenceSemantics.ClassifyArtifact(writable).Outcome, Is.EqualTo(RecordingOutcome.Incomplete(IncompleteReason.SinkFault)));

        var unwritable = new EvidenceFixture().Open().Admit("r1").Permit("r1").Build();
        Assert.That(EvidenceSemantics.ClassifyArtifact(unwritable).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void AfterE4BeforeE7TerminalKnownButArtifactInterrupted()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Permit("r1").Terminal("r1", InteractionOutcome.Succeeded).Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Succeeded));
        Assert.That(EvidenceSemantics.ClassifyArtifact(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void E7WriteFaultReaderInfersInterrupted()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Permit("r1").Terminal("r1", InteractionOutcome.Succeeded).Build();

        Assert.That(EvidenceSemantics.ClassifyArtifact(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void PreEffectCancelIsReplayableWithPhaseBeforeEffect()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Terminal("r1", InteractionOutcome.Cancelled, cancellationPhase: CancellationPhase.BeforeEffect).Close().Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.TerminalWithoutEffect));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Cancelled));
        Assert.That(EvidenceSemantics.ScanStaticReplayHazards(facts), Is.Empty);
        Assert.That(EvidenceSemantics.ClassifyArtifact(facts).Outcome, Is.EqualTo(RecordingOutcome.Completed));
    }

    [Test]
    public void MidEffectCancelIsIncomparableCancellationTimingAtThatEntry()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Permit("r1").Terminal("r1", InteractionOutcome.Cancelled, cancellationPhase: CancellationPhase.DuringEffect).Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Cancelled));

        var hazard = EvidenceSemantics.ScanStaticReplayHazards(facts).Single();
        Assert.That(hazard.Reason, Is.EqualTo(IncomparableReason.CancellationTiming));
    }

    [Test]
    public void ExternalMutationDuringActiveInteractionMarksContaminationAndStopsBeforeTheEffect()
    {
        var fixture = new EvidenceFixture().Open().Admit("r1").Permit("r1").Terminal("r1", InteractionOutcome.Succeeded);
        var facts = fixture.Barrier(2, fixture.LastSequence.Value, "r1").Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.Contaminated, Is.True);
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Succeeded), "outcome stays per the interaction's own evidence");
        Assert.That(classification.StrictReplayStopsBeforeEffect, Is.True);

        var terminatedFixture = new EvidenceFixture().Open().Admit("r2").Permit("r2").Terminal("r2", InteractionOutcome.Succeeded);
        var terminated = terminatedFixture.Barrier(2, terminatedFixture.LastSequence.Value, "r2").Close(RecordingCloseReason.Incomplete(IncompleteReason.ExternalMutation)).Build();
        Assert.That(EvidenceSemantics.ClassifyArtifact(terminated).Outcome, Is.EqualTo(RecordingOutcome.Incomplete(IncompleteReason.ExternalMutation)));
    }

    [Test]
    public void RuntimeCrashArtifactInterruptedUnlessE7WasDurable()
    {
        var withoutClose = new EvidenceFixture().Open().Admit("r1").Permit("r1").Terminal("r1", InteractionOutcome.Succeeded).Build();
        Assert.That(EvidenceSemantics.ClassifyArtifact(withoutClose).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));

        var withClose = new EvidenceFixture().Open().Admit("r1").Permit("r1").Terminal("r1", InteractionOutcome.Succeeded).Close().Build();
        Assert.That(EvidenceSemantics.ClassifyArtifact(withClose).Outcome, Is.EqualTo(RecordingOutcome.Completed));
    }

    [Test]
    public void IncarnationChangeClosesIncompleteIncarnationChangedIfWritableElseInterrupted()
    {
        var writable = new EvidenceFixture().Open().Close(RecordingCloseReason.Incomplete(IncompleteReason.IncarnationChanged)).Build();
        Assert.That(EvidenceSemantics.ClassifyArtifact(writable).Outcome, Is.EqualTo(RecordingOutcome.Incomplete(IncompleteReason.IncarnationChanged)));

        var unwritable = new EvidenceFixture().Open().Build();
        Assert.That(EvidenceSemantics.ClassifyArtifact(unwritable).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void CapacityExhaustionBothColumnsCarryTheirReservedCodes()
    {
        Assert.That(RejectionReason.CapacityExhausted.IsCanonical, Is.True);

        var sizeLimited = new EvidenceFixture().Open().Close(RecordingCloseReason.Incomplete(IncompleteReason.SizeLimit)).Build();
        Assert.That(EvidenceSemantics.ClassifyArtifact(sizeLimited).Outcome, Is.EqualTo(RecordingOutcome.Incomplete(IncompleteReason.SizeLimit)));
    }
}
