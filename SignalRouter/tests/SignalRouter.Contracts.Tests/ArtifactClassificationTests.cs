using NUnit.Framework;

namespace UnityKits.SignalRouter.Contracts.Tests;

public sealed class ArtifactClassificationTests
{
    [Test]
    public void BaseBlobOrE1NotDurableIsOpenFailed()
    {
        var baseNotDurable = new EvidenceFixture().Open().Build(baseSnapshotDurable: false);
        Assert.That(EvidenceSemantics.ClassifyArtifact(baseNotDurable).Outcome, Is.EqualTo(RecordingOutcome.OpenFailed));

        var noOpen = new EvidenceFixture().Build();
        Assert.That(EvidenceSemantics.ClassifyArtifact(noOpen).Outcome, Is.EqualTo(RecordingOutcome.OpenFailed));
    }

    [Test]
    public void CompletedRequiresE7ClosureAndRules()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Permit("r1").Terminal("r1", InteractionOutcome.Succeeded).Close().Build();

        var classification = EvidenceSemantics.ClassifyArtifact(facts);
        Assert.That(classification.Outcome, Is.EqualTo(RecordingOutcome.Completed));
        Assert.That(classification.Closure, Is.EqualTo(ClosureCheckResult.Verified));
        Assert.That(classification.Violations, Is.Empty);
    }

    [Test]
    public void DeclaredIncompleteIsHonoredWhenClosureVerifies()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Close(RecordingCloseReason.Incomplete(OutcomeReason.SizeLimit)).Build();

        Assert.That(EvidenceSemantics.ClassifyArtifact(facts).Outcome, Is.EqualTo(RecordingOutcome.Incomplete(OutcomeReason.SizeLimit)));
    }

    [Test]
    public void MissingE7IsInterrupted()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Permit("r1").Terminal("r1", InteractionOutcome.Succeeded).Build();

        Assert.That(EvidenceSemantics.ClassifyArtifact(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void ClosureVerificationFailureIsInterruptedNeverCompleted()
    {
        var wrongCount = new EvidenceFixture().Open().Close(declaredEventCountOverride: 99).Build();
        var wrongCountClassification = EvidenceSemantics.ClassifyArtifact(wrongCount);
        Assert.That(wrongCountClassification.Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
        Assert.That(wrongCountClassification.Closure, Is.EqualTo(ClosureCheckResult.EventCountMismatch));

        var unreachable = new EvidenceFixture().Open().Close(omitReachableContentId: true).Build();
        var unreachableClassification = EvidenceSemantics.ClassifyArtifact(unreachable);
        Assert.That(unreachableClassification.Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
        Assert.That(unreachableClassification.Closure, Is.EqualTo(ClosureCheckResult.UnreachableContentId));
    }

    [Test]
    public void SurplusDeclaredContentIdIsInterrupted()
    {
        var facts = new EvidenceFixture().Open().Close(extraDeclaredContentId: true).Build();

        var classification = EvidenceSemantics.ClassifyArtifact(facts);
        Assert.That(classification.Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
        Assert.That(classification.Closure, Is.EqualTo(ClosureCheckResult.SurplusDeclaredContentId));
    }

    [Test]
    public void ExternalIntegrityFailureIsInterrupted()
    {
        var facts = new EvidenceFixture().Open().Close().Build(externalIntegrityFailure: true);

        Assert.That(EvidenceSemantics.ClassifyArtifact(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void SelfDeclaredCompletedOverViolatedRulesReadsInterrupted()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Permit("r1").Close().Build();

        Assert.That(EvidenceSemantics.ClassifyArtifact(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void SelfDeclaredIncompleteWithFailingClosureReadsInterrupted()
    {
        var facts = new EvidenceFixture().Open().Close(RecordingCloseReason.Incomplete(OutcomeReason.SinkFault), declaredEventCountOverride: 42).Build();

        Assert.That(EvidenceSemantics.ClassifyArtifact(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void CutsAfterTheCloseFenceReadInterrupted()
    {
        var facts = new EvidenceFixture().Open().Close().Admit("late").Build();

        Assert.That(EvidenceSemantics.ClassifyArtifact(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }
}
