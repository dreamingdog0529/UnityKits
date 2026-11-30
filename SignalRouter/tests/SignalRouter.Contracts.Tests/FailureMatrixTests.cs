using System.Linq;
using NUnit.Framework;

namespace SignalRouter.Contracts.Tests;

public sealed class FailureMatrixTests
{
    [Test]
    public void BeforeBaseBlobOrE1Durable_RecordingAnswersOpenFailed()
    {
        // 行です。「base blob / E1 の永続化より前」―「OpenFailed。孤児の blob は GC の対象になります」。
        var facts = new EvidenceFixture().Open().Build(baseSnapshotDurable: false);
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(facts).Outcome,
            Is.EqualTo(RecordingOutcome.OpenFailed)
        );
    }

    [Test]
    public void AfterE2BeforeE3_NoEffectOccurredAndArtifactIsIncompleteOrInterrupted()
    {
        // 行です。「E2 のあと、E3 より前」―「エフェクトは起きていません（E3 が許可です）」／
        // 「アーティファクトは Incomplete／Interrupted」。
        var interrupted = new EvidenceFixture().Open().Admit("r1").Build();
        var classification = EvidenceSemantics.ClassifyInteractions(interrupted)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.AdmittedOnly));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.OutcomeUnknown));
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(interrupted).Outcome,
            Is.EqualTo(RecordingOutcome.Interrupted)
        );

        var selfDeclaredComplete = new EvidenceFixture().Open().Admit("r1").Close().Build();
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(selfDeclaredComplete).Outcome,
            Is.Not.EqualTo(RecordingOutcome.Completed)
        );
    }

    [Test]
    public void AfterE3BeforeE4_OutcomeUnknownAndStrictReplayStopsBeforeThisEffect()
    {
        // 行です。「E3 のあと、E4 より前」―「OutcomeUnknown」／「厳密な再生は、この
        // エフェクトの前に止まります」。
        var facts = new EvidenceFixture().Open().Admit("r1").Permit("r1").Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.OutcomeUnknown));

        var hazard = EvidenceSemantics.ScanStaticReplayHazards(facts).Single();
        Assert.That(hazard.Kind, Is.EqualTo(StaticReplayHazardKind.OutcomeUnknownShape));
        Assert.That(
            hazard.Position,
            Is.EqualTo(new EvidenceFixture().Open().Admit("r1").Permit("r1").SequenceOfPermit("r1"))
        );
    }

    [Test]
    public void EffectDoneE4AppendFails_RecordingAloneFails()
    {
        // 行です。「エフェクトが終わって、E4 の追加が失敗（sink の障害）」―記録の列は、
        // 「書けるならアーティファクトは Incomplete(SinkFault)、そうでなければ Interrupted」です。
        // インタラクションの列（RecoveryIndex 経由で本物のターミナルが保持されます）は、カーネルの
        // 層の動きです。台帳を見てください。
        var writable = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Permit("r1")
            .Close(RecordingCloseReason.Incomplete(IncompleteReason.SinkFault))
            .Build();
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(writable).Outcome,
            Is.EqualTo(RecordingOutcome.Incomplete(IncompleteReason.SinkFault))
        );

        var unwritable = new EvidenceFixture().Open().Admit("r1").Permit("r1").Build();
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(unwritable).Outcome,
            Is.EqualTo(RecordingOutcome.Interrupted)
        );
    }

    [Test]
    public void AfterE4BeforeE7_TerminalKnownButArtifactInterrupted()
    {
        // 行です。「E4 のあと、E7 より前」―「ターミナルは分かっていて問い合わせできます」／
        // 「アーティファクトは Interrupted（閉じられていません）」。記録の失敗が、インタラクションの
        // 本当の結果を書き換えることはありません。
        var facts = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Permit("r1")
            .Terminal("r1", InteractionOutcome.Succeeded)
            .Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Succeeded));
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(facts).Outcome,
            Is.EqualTo(RecordingOutcome.Interrupted)
        );
    }

    [Test]
    public void E7WriteFault_ReaderInfersInterrupted()
    {
        // 行です。「E7 の書き込みの障害」―「Completed にはなりません。リーダーは Interrupted と推測します」。
        var facts = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Permit("r1")
            .Terminal("r1", InteractionOutcome.Succeeded)
            .Build();

        Assert.That(
            EvidenceSemantics.ClassifyArtifact(facts).Outcome,
            Is.EqualTo(RecordingOutcome.Interrupted)
        );
    }

    [Test]
    public void PreEffectCancel_IsReplayableWithPhaseBeforeEffect()
    {
        // 行です。「エフェクト前のキャンセル」―「phase = BeforeEffect で Cancelled」／
        // 「合成したキャンセル済みトークンで再生できます」（停止候補はありません）。
        var facts = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Terminal(
                "r1",
                InteractionOutcome.Cancelled,
                cancellationPhase: CancellationPhase.BeforeEffect
            )
            .Close()
            .Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.Shape, Is.EqualTo(InteractionShape.TerminalWithoutEffect));
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Cancelled));
        Assert.That(EvidenceSemantics.ScanStaticReplayHazards(facts), Is.Empty);
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(facts).Outcome,
            Is.EqualTo(RecordingOutcome.Completed)
        );
    }

    [Test]
    public void MidEffectCancel_IsIncomparableCancellationTimingAtThatEntry()
    {
        // 行です。「エフェクトの途中のキャンセル」―「ターミナルが分かることもあります（Cancelled で、
        // phase = DuringEffect）」／「そのエントリで Incomparable(CancellationTiming)」。
        var facts = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Permit("r1")
            .Terminal(
                "r1",
                InteractionOutcome.Cancelled,
                cancellationPhase: CancellationPhase.DuringEffect
            )
            .Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.ReaderOutcome, Is.EqualTo(InteractionOutcome.Cancelled));

        var hazard = EvidenceSemantics.ScanStaticReplayHazards(facts).Single();
        Assert.That(hazard.Reason, Is.EqualTo(IncomparableReason.CancellationTiming));
    }

    [Test]
    public void ExternalMutationDuringActiveInteraction_MarksContaminationAndStopsBeforeTheEffect()
    {
        // 行です。「実行中のインタラクションのあいだの外部の変更」―「インタラクションには汚染の
        // 印が付き、結果は自身の証拠によります」／「E5 の区間です。厳密な再生は、汚染された
        // エフェクトの前に止まります」。
        var fixture = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Permit("r1")
            .Terminal("r1", InteractionOutcome.Succeeded);
        var facts = fixture.Barrier(2, fixture.LastSequence.Value, "r1").Build();

        var classification = EvidenceSemantics.ClassifyInteractions(facts)[0];
        Assert.That(classification.Contaminated, Is.True);
        Assert.That(
            classification.ReaderOutcome,
            Is.EqualTo(InteractionOutcome.Succeeded),
            "outcome stays per the interaction's own evidence"
        );
        Assert.That(classification.StrictReplayStopsBeforeEffect, Is.True);

        // 方針の別の形です。バリアがアーティファクトを Incomplete(ExternalMutation) で終わらせます。
        var terminatedFixture = new EvidenceFixture()
            .Open()
            .Admit("r2")
            .Permit("r2")
            .Terminal("r2", InteractionOutcome.Succeeded);
        var terminated = terminatedFixture
            .Barrier(2, terminatedFixture.LastSequence.Value, "r2")
            .Close(RecordingCloseReason.Incomplete(IncompleteReason.ExternalMutation))
            .Build();
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(terminated).Outcome,
            Is.EqualTo(RecordingOutcome.Incomplete(IncompleteReason.ExternalMutation))
        );
    }

    [Test]
    public void RuntimeCrash_ArtifactInterruptedUnlessE7WasDurable()
    {
        // 行です。「ランタイムのクラッシュ」―記録の列は「E7 が永続化されていなければ、アーティファクトは
        // Interrupted」です。インタラクションの保持や問い合わせは、カーネルの動きです。
        var withoutClose = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Permit("r1")
            .Terminal("r1", InteractionOutcome.Succeeded)
            .Build();
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(withoutClose).Outcome,
            Is.EqualTo(RecordingOutcome.Interrupted)
        );

        var withClose = new EvidenceFixture()
            .Open()
            .Admit("r1")
            .Permit("r1")
            .Terminal("r1", InteractionOutcome.Succeeded)
            .Close()
            .Build();
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(withClose).Outcome,
            Is.EqualTo(RecordingOutcome.Completed)
        );
    }

    [Test]
    public void IncarnationChange_ClosesIncompleteIncarnationChangedIfWritableElseInterrupted()
    {
        // 行です。「Incarnation の変更」―記録の列は「古い incarnation に結びついた記録は、書けるなら
        // Incomplete(IncarnationChanged) で閉じて、そうでなければ Interrupted」です。
        //
        var writable = new EvidenceFixture()
            .Open()
            .Close(RecordingCloseReason.Incomplete(IncompleteReason.IncarnationChanged))
            .Build();
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(writable).Outcome,
            Is.EqualTo(RecordingOutcome.Incomplete(IncompleteReason.IncarnationChanged))
        );

        var unwritable = new EvidenceFixture().Open().Build();
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(unwritable).Outcome,
            Is.EqualTo(RecordingOutcome.Interrupted)
        );
    }

    [Test]
    public void CapacityExhaustion_BothColumnsCarryTheirReservedCodes()
    {
        // 行です。「容量の使い切り」―「新しい受け付けは拒否されます
        // （Rejected(CapacityExhausted)）」／「記録の方針によります。
        // Incomplete(SizeLimit)、チャンクの切り替え、または通常の閉じ方です」。拒否の動き
        // そのものはカーネルの層で、コードとアーティファクトの答えは契約の層です。
        //
        Assert.That(RejectionReason.CapacityExhausted.IsCanonical, Is.True);

        var sizeLimited = new EvidenceFixture()
            .Open()
            .Close(RecordingCloseReason.Incomplete(IncompleteReason.SizeLimit))
            .Build();
        Assert.That(
            EvidenceSemantics.ClassifyArtifact(sizeLimited).Outcome,
            Is.EqualTo(RecordingOutcome.Incomplete(IncompleteReason.SizeLimit))
        );
    }
}
