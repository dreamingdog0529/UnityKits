using NUnit.Framework;

namespace SignalRouter.Contracts.Tests;

public sealed class ArtifactClassificationTests
{
    [Test]
    public void BaseBlobOrE1NotDurableIsOpenFailed()
    {
        // 1行目です。「Base blob か E1 が永続化されていない | OpenFailed」。
        var baseNotDurable = new EvidenceFixture().Open().Build(baseSnapshotDurable: false);
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(baseNotDurable).Outcome,
            Is.EqualTo(RecordingOutcome.OpenFailed));

        var noOpen = new EvidenceFixture().Build();
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(noOpen).Outcome,
            Is.EqualTo(RecordingOutcome.OpenFailed));
    }

    [Test]
    public void CompletedRequiresE7ClosureAndRules()
    {
        // 2行目です。「E1 があって、E7 が Completed で、閉じ方の検証が通り、R1/R3 が成り立つ | Completed」。
        var facts = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Permit("r1")
            .Terminal("r1", InteractionOutcome.Succeeded)
            .Close()
            .Build();

        var classification = EvidenceSemantics.ClassifyArtifact(facts);
        Assert.That(classification.Outcome, Is.EqualTo(RecordingOutcome.Completed));
        Assert.That(classification.Closure, Is.EqualTo(ClosureCheckResult.Verified));
        Assert.That(classification.Violations, Is.Empty);
    }

    [Test]
    public void DeclaredIncompleteIsHonoredWhenClosureVerifies()
    {
        // 3行目です。「E1 があって、E7 が Incomplete(reason) | Incomplete(reason)」。
        var facts = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Close(RecordingCloseReason.Incomplete(IncompleteReason.SizeLimit))
            .Build();

        Assert.That(
            EvidenceSemantics.ClassifyArtifact(facts).Outcome,
            Is.EqualTo(RecordingOutcome.Incomplete(IncompleteReason.SizeLimit)));
    }

    [Test]
    public void MissingE7IsInterrupted()
    {
        // 4行目です。「E1 があって、E7 がない | Interrupted」。E7 がないことには意味があります（§5.9）。
        var facts = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Permit("r1")
            .Terminal("r1", InteractionOutcome.Succeeded)
            .Build();

        Assert.That(
            EvidenceSemantics.ClassifyArtifact(facts).Outcome,
            Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void ClosureVerificationFailureIsInterruptedNeverCompleted()
    {
        // 5行目です。「E7 はあるけれど閉じ方の検証が失敗する | Interrupted（改ざんされたか、
        // ちぎれたもの。Completed にはならない）」。再計算できる両方の形を見ます。
        var wrongCount = new EvidenceFixture()
            .Open()
            .Close(declaredEventCountOverride: 99)
            .Build();
        var wrongCountClassification = EvidenceSemantics.ClassifyArtifact(wrongCount);
        Assert.That(wrongCountClassification.Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
        Assert.That(wrongCountClassification.Closure, Is.EqualTo(ClosureCheckResult.EventCountMismatch));

        var unreachable = new EvidenceFixture()
            .Open()
            .Close(omitReachableContentId: true)
            .Build();
        var unreachableClassification = EvidenceSemantics.ClassifyArtifact(unreachable);
        Assert.That(unreachableClassification.Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
        Assert.That(unreachableClassification.Closure, Is.EqualTo(ClosureCheckResult.UnreachableContentId));
    }

    [Test]
    public void SurplusDeclaredContentIdIsInterrupted()
    {
        // §5.9 は到達できる集合を正確に定義しています。参照されていない余分な ContentId を
        // 持った申告は、検証が通りません。
        var facts = new EvidenceFixture()
            .Open()
            .Close(extraDeclaredContentId: true)
            .Build();

        var classification = EvidenceSemantics.ClassifyArtifact(facts);
        Assert.That(classification.Outcome, Is.EqualTo(RecordingOutcome.Interrupted));
        Assert.That(classification.Closure, Is.EqualTo(ClosureCheckResult.SurplusDeclaredContentId));
    }

    [Test]
    public void ExternalIntegrityFailureIsInterrupted()
    {
        // コーデックの層の完全性（blob の存在やダイジェスト）は、渡される事実です。それが失敗
        // すると、アーティファクトが Completed になることはありません（§5.9、§6.3）。
        var facts = new EvidenceFixture()
            .Open()
            .Close()
            .Build(externalIntegrityFailure: true);

        Assert.That(
            EvidenceSemantics.ClassifyArtifact(facts).Outcome,
            Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void SelfDeclaredCompletedOverViolatedRulesReadsInterrupted()
    {
        // §6.3 の優先順位です。「R1 か R3 に反する証拠の上で Completed を申告する E7 は、
        // Interrupted と読みます」。
        var facts = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Permit("r1")
            .Close()
            .Build();

        Assert.That(
            EvidenceSemantics.ClassifyArtifact(facts).Outcome,
            Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void SelfDeclaredIncompleteWithFailingClosureReadsInterrupted()
    {
        // §6.3 の優先順位です。「Incomplete(reason) が尊重されるのは、E7 が永続化されていて、
        // その閉じ方の材料の検証が通るときだけです」。
        var facts = new EvidenceFixture()
            .Open()
            .Close(
                RecordingCloseReason.Incomplete(IncompleteReason.SinkFault),
                declaredEventCountOverride: 42)
            .Build();

        Assert.That(
            EvidenceSemantics.ClassifyArtifact(facts).Outcome,
            Is.EqualTo(RecordingOutcome.Interrupted));
    }

    [Test]
    public void CutsAfterTheCloseFenceReadInterrupted()
    {
        // E7 は閉じる側のフェンスです（§5.9）。それを越えて追加された証拠は、ちぎれたものです。
        var facts = new EvidenceFixture()
            .Open()
            .Close()
            .Admit("late")
            .Build();

        Assert.That(
            EvidenceSemantics.ClassifyArtifact(facts).Outcome,
            Is.EqualTo(RecordingOutcome.Interrupted));
    }
}
