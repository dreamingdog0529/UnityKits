using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

public sealed class ArtifactClassificationTests
{
    [Test]
    public void BaseBlobOrE1NotDurableIsOpenFailed()
    {
        var baseNotDurable = new EvidenceFixture().Open().Build(baseSnapshotDurable: false);
        Assert.That(EvidenceRules.ClassifySession(baseNotDurable).Outcome, Is.EqualTo(RecordingOutcome.OpenFailed));

        var noOpen = new EvidenceFixture().Build();
        Assert.That(EvidenceRules.ClassifySession(noOpen).Outcome, Is.EqualTo(RecordingOutcome.OpenFailed));
    }

    [Test]
    public void CompletedRequiresE7ClosureAndRules()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Terminal("r1", InteractionOutcome.Succeeded).Close().Build();

        var classification = EvidenceRules.ClassifySession(facts);
        Assert.That(classification.Outcome, Is.EqualTo(RecordingOutcome.Completed));
        Assert.That(classification.Closure, Is.EqualTo(ClosureCheckResult.Verified));
        Assert.That(classification.Violations, Is.Empty);
    }

    [Test]
    public void DeclaredIncompleteIsHonoredWhenClosureVerifies()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Close(RecordingCloseReason.Incomplete(OutcomeReason.SizeLimit)).Build();

        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.EqualTo(RecordingOutcome.Incomplete(OutcomeReason.SizeLimit)));
    }

    [Test]
    public void MissingE7IsInterrupted()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Terminal("r1", InteractionOutcome.Succeeded).Build();

        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void ClosureVerificationFailureIsInterruptedNeverCompleted()
    {
        var wrongCount = new EvidenceFixture().Open().Close(declaredEventCountOverride: 99).Build();
        var wrongCountClassification = EvidenceRules.ClassifySession(wrongCount);
        Assert.That(wrongCountClassification.Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
        Assert.That(wrongCountClassification.Closure, Is.EqualTo(ClosureCheckResult.EventCountMismatch));

        var unreachable = new EvidenceFixture().Open().Close(omitReachableDigest: true).Build();
        var unreachableClassification = EvidenceRules.ClassifySession(unreachable);
        Assert.That(unreachableClassification.Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
        Assert.That(unreachableClassification.Closure, Is.EqualTo(ClosureCheckResult.UnreachableDigest));
    }

    [Test]
    public void SurplusDeclaredDigestIsInterrupted()
    {
        var facts = new EvidenceFixture().Open().Close(extraDeclaredDigest: true).Build();

        var classification = EvidenceRules.ClassifySession(facts);
        Assert.That(classification.Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
        Assert.That(classification.Closure, Is.EqualTo(ClosureCheckResult.SurplusDeclaredDigest));
    }

    [Test]
    public void ExternalIntegrityFailureIsInterrupted()
    {
        var facts = new EvidenceFixture().Open().Close().Build(externalIntegrityFailure: true);

        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void SelfDeclaredCompletedOverViolatedRulesReadsInterrupted()
    {
        var facts = new EvidenceFixture().Open().Admit("r1").Dispatch("r1").Close().Build();

        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void SelfDeclaredIncompleteWithFailingClosureReadsInterrupted()
    {
        var facts = new EvidenceFixture().Open().Close(RecordingCloseReason.Incomplete(OutcomeReason.SinkFault), declaredEventCountOverride: 42).Build();

        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void CheckpointsAfterTheCloseFenceReadInterrupted()
    {
        var facts = new EvidenceFixture().Open().Close().Admit("late").Build();

        Assert.That(EvidenceRules.ClassifySession(facts).Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
    }
}
