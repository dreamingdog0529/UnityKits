using System.Linq;
using NUnit.Framework;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel.Tests;

public sealed class CheckpointTimelineTests
{
    private static readonly Principal _recorder = new(
        Principal.WellKnownKinds.TestHarness,
        "recorder"
    );

    [Test]
    public void WithoutACodecTheTimelineStaysInert()
    {
        var fixture = new KernelFixture();
        fixture.PublishInventory(1);
        fixture.PumpUntilIdle();
        Assert.That(fixture.Runtime.Timeline.Snapshot(_recorder), Is.Empty);
    }

    [Test]
    public void TimelineReadingIsPrincipalBoundDefaultDeny()
    {
        var fixture = new KernelFixture(codec: new TestCanonicalStateCodec());
        fixture.PublishInventory(1);
        fixture.PumpUntilIdle();

        Assert.That(fixture.Runtime.Timeline.Snapshot(_recorder), Is.Not.Empty);
        Assert.That(
            fixture.Runtime.Timeline.Snapshot(KernelFixture._agent),
            Is.Empty,
            "record-view ContentIds never reach an agent-domain reader"
        );
        Assert.That(
            fixture.Runtime.Timeline.Snapshot(new Principal("UnknownKind", "nobody")),
            Is.Empty,
            "an unbound principal answers exactly as an empty timeline"
        );
    }

    [Test]
    public void RevisionAdvancesProduceCheckpointsWithCausationMetadata()
    {
        var fixture = new KernelFixture(codec: new TestCanonicalStateCodec());
        fixture.Executor.OnExecute = _ =>
            fixture.Runtime.Registry.UpdateAttributes(
                fixture.SaveNode,
                ValueArray<NodeAttribute>.From(
                    new[]
                    {
                        new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard),
                    }
                ),
                observer: null
            );
        fixture.PumpUntilIdle();

        // 変更が原因で進んだケースです。エフェクトがノードを更新し、ターミナルが
        // そのウォーターマークでコミットして、チェックポイントが原因となった順序を指します。
        fixture.Submit("r1");
        fixture.PumpUntilIdle();
        fixture.Executor.CompleteLast(
            EffectResolution.Succeeded(
                new CompletionEvidence(
                    KernelFixture._applied,
                    CompletionEvidenceKind.Applied,
                    default
                )
            )
        );
        fixture.PumpUntilIdle();

        var afterEffect = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(afterEffect, Is.Not.Empty);
        Assert.That(
            afterEffect[^1].CausingOrder,
            Is.EqualTo(new LogicalOrder(1)),
            "the entry at the terminal's watermark cites the interaction's order"
        );

        // ソースだけで進んだ場合は、原因となった順序を持ちません（ADR 0009 のとおり、LogicalOrder を
        // でっち上げたりはしません）。
        fixture.PublishInventory(5);
        fixture.PumpUntilIdle();
        var afterPublication = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(afterPublication[^1].CausingOrder, Is.Null);
        Assert.That(
            afterPublication[^1].Revision.Value,
            Is.GreaterThan(afterEffect[^1].Revision.Value)
        );
        Assert.That(
            afterPublication.Select(entry => entry.EntrySequence),
            Is.Ordered.Ascending,
            "the deterministic per-feed entry sequence"
        );
    }

    [Test]
    public void ABudgetStarvedPumpRecordsAGapAndTheNextCheckpointResyncs()
    {
        // 1回のポンプで観測予算を使い切り（ピン留めされたスナップショット）、あわせて
        // リビジョンも進む（発行）ケースです。フィードはチェックポイントを保持できないので、
        // この進行はギャップになり、次にうまく作れたチェックポイントがその印を引き継ぎます
        // （observation-state.md §4 のハートビート、ADR 0011）。
        var view = new ViewContractRef(
            new ViewContractId("agent-standard"),
            new ContractVersion(1, 0)
        );
        var fixture = new KernelFixture(
            codec: new TestCanonicalStateCodec(),
            observationBudgetNodes: 1,
            start: false
        );
        fixture.Runtime.Bootstrap.RegisterViewContract(
            new ViewContractDescriptor(
                view,
                ViewFamily.Agent,
                "root",
                maxNodes: 256,
                maxFieldBytes: 4096,
                includeKeylessNodes: false
            )
        );
        fixture.Runtime.Start(fixture.Executor);
        fixture.PublishInventory(1);
        fixture.PumpUntilIdle();
        var baseline = fixture.Runtime.Timeline.Snapshot(_recorder).Count;

        var observer = new RecordingSnapshotObserver();
        fixture.Runtime.Control.RequestSnapshot(view, KernelFixture._agent, "root", observer);
        fixture.PublishInventory(2);
        fixture.Pump();
        Assert.That(observer.Pinned, Has.Count.EqualTo(1), "the snapshot consumed the pump budget");
        Assert.That(
            fixture.Runtime.Timeline.Snapshot(_recorder).Count,
            Is.EqualTo(baseline),
            "no checkpoint could be retained this pump — the advance is a gap"
        );

        fixture.PublishInventory(3);
        fixture.PumpUntilIdle();
        var entries = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(entries.Count, Is.GreaterThan(baseline));
        Assert.That(
            entries[^1].AfterGap,
            Is.True,
            "the resynchronizing checkpoint carries the mark"
        );
    }

    private sealed class ThrowingCodec : ICanonicalStateCodec
    {
        public CanonicalStateResult Encode(ObservationMaterialization materialization) =>
            throw new System.InvalidOperationException("codec exploded");
    }

    [Test]
    public void AThrowingCodecNeverSuppressesTheTrueTerminal()
    {
        // codex のレビューで見つかったケースです。ターミナルは after 側の基準を取り込む前にコミットされるので、
        // コーデックが失敗しても、記録だけが劣化します（guarantees.md §7）。
        var fixture = new KernelFixture(codec: new ThrowingCodec());
        fixture.Submit("r1");
        fixture.PumpUntilIdle();
        fixture.Executor.CompleteLast(
            EffectResolution.Succeeded(
                new CompletionEvidence(
                    KernelFixture._applied,
                    CompletionEvidenceKind.Applied,
                    default
                )
            )
        );
        fixture.PumpUntilIdle();

        Assert.That(
            fixture.Query("r1"),
            Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded))
        );
        Assert.That(fixture.TraceKinds(), Has.Some.Contains("AfterBasisUnavailable"));
        Assert.That(
            fixture.Runtime.RecordObservation.TryGetAfterMaterialization(
                new RequestId("r1"),
                out _
            ),
            Is.False,
            "no basis was retained — honest absence, never a crash"
        );
    }

    [Test]
    public void TheFeedNeverRunsPastThePumpDeadlineAndRetriesLater()
    {
        // codex のレビューで見つかったケースです。期限を使い切ったポンプでは、マテリアライズもコーデックの
        // 呼び出しもしてはいけません。観測できなかったリビジョンは、次のポンプでやり直します。
        var fixture = new KernelFixture(codec: new TestCanonicalStateCodec());
        fixture.PumpUntilIdle();
        var baseline = fixture.Runtime.Timeline.Snapshot(_recorder).Count;

        fixture.PublishInventory(1);
        fixture.Clock._value = 10;
        fixture.Runtime.Pump(
            new PumpBudget(
                maxTurns: 64,
                deadline: 5,
                new LogicalTime(fixture.LogicalNow),
                FramePhase.Update
            )
        );
        Assert.That(
            fixture.Runtime.Timeline.Snapshot(_recorder).Count,
            Is.EqualTo(baseline),
            "no checkpoint work past the deadline"
        );

        fixture.PumpUntilIdle();
        Assert.That(
            fixture.Runtime.Timeline.Snapshot(_recorder).Count,
            Is.GreaterThan(baseline),
            "the unobserved revision is checkpointed at the next pump without another mutation"
        );
    }

    [Test]
    public void ASkippedRevisionIsRetriedWithoutAnotherMutation()
    {
        // codex のレビューで見つかったケースです。予算不足のフィードは、そのリビジョンを観測済みにしてはいけません。
        // すぐ次のポンプでやり直し、チェックポイントがギャップの印を引き継ぎます。
        var view = new ViewContractRef(
            new ViewContractId("agent-standard"),
            new ContractVersion(1, 0)
        );
        var fixture = new KernelFixture(
            codec: new TestCanonicalStateCodec(),
            observationBudgetNodes: 1,
            start: false
        );
        fixture.Runtime.Bootstrap.RegisterViewContract(
            new ViewContractDescriptor(
                view,
                ViewFamily.Agent,
                "root",
                maxNodes: 256,
                maxFieldBytes: 4096,
                includeKeylessNodes: false
            )
        );
        fixture.Runtime.Start(fixture.Executor);
        fixture.PublishInventory(1);
        fixture.PumpUntilIdle();
        var baseline = fixture.Runtime.Timeline.Snapshot(_recorder).Count;

        var observer = new RecordingSnapshotObserver();
        fixture.Runtime.Control.RequestSnapshot(view, KernelFixture._agent, "root", observer);
        fixture.PublishInventory(2);
        fixture.Pump();
        Assert.That(fixture.Runtime.Timeline.Snapshot(_recorder).Count, Is.EqualTo(baseline));

        fixture.Pump();
        var entries = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(entries.Count, Is.GreaterThan(baseline), "retried against the fresh budget");
        Assert.That(entries[^1].AfterGap, Is.True);
    }

    [Test]
    public void MixedCausesInOnePumpNeverMisattributeASourceAdvance()
    {
        // codex のレビューで見つかったケースです。エフェクトなしの拒否が、ソースの発行と同じポンプで
        // 終わるとき、その順序をソースだけのチェックポイントに貸してはいけません。
        var failingPrecondition = new PredicateDefinition(
            ValueArray<PredicateClause>.From(
                new[]
                {
                    new PredicateClause(
                        new ClauseId("c0"),
                        new ComparisonExpression(
                            new FieldPath("nodes/save/attributes/label"),
                            ComparisonOperator.Eq,
                            PredicateOperand.Of("NeverThisValue")
                        )
                    ),
                }
            )
        );
        var fixture = new KernelFixture(
            codec: new TestCanonicalStateCodec(),
            invokePrecondition: failingPrecondition
        );
        fixture.PumpUntilIdle();

        fixture.Submit("r1");
        fixture.PublishInventory(1);
        fixture.PumpUntilIdle();

        Assert.That(
            fixture.Query("r1"),
            Is.EqualTo(QueryAnswer.Rejected(RejectionReason.PreconditionFailed))
        );
        var entries = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(
            entries[^1].CausingOrder,
            Is.Null,
            "the advance was the publication's; the rejected interaction mutated nothing"
        );
    }

    [Test]
    public void ASelfEvictedCheckpointIsAGapNotASilentSuccess()
    {
        // codex のレビューで見つかったケースです。保持の上限より大きいエントリは、自分自身を追い出します。
        // フィードはギャップを記録して、次に保持できるチェックポイントがその印を
        // 引き継がないといけません。
        var fixture = new KernelFixture(
            codec: new TestCanonicalStateCodec(),
            timelineRetentionBytes: 450
        );
        fixture.PumpUntilIdle();
        Assert.That(
            fixture.Runtime.Timeline.Snapshot(_recorder),
            Is.Not.Empty,
            "the small world fits"
        );

        fixture.Runtime.Registry.UpdateAttributes(
            fixture.SaveNode,
            ValueArray<NodeAttribute>.From(
                new[]
                {
                    new NodeAttribute(
                        "label",
                        FieldValue.Of(new string('x', 600)),
                        Sensitivity.Standard
                    ),
                }
            ),
            observer: null
        );
        fixture.PumpUntilIdle();
        var afterBig = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(
            afterBig.All(entry => entry.Revision.Value < 100) && afterBig.Count <= 1,
            Is.True,
            "the oversized checkpoint never pretends to be retained"
        );

        fixture.Runtime.Registry.UpdateAttributes(
            fixture.SaveNode,
            ValueArray<NodeAttribute>.From(
                new[] { new NodeAttribute("label", FieldValue.Of("small"), Sensitivity.Standard) }
            ),
            observer: null
        );
        fixture.PumpUntilIdle();
        var entries = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(
            entries[^1].AfterGap,
            Is.True,
            "the resynchronizing checkpoint carries the mark"
        );
    }

    [Test]
    public void RetentionKeepsTheNewestEntriesOnly()
    {
        var fixture = new KernelFixture(
            codec: new TestCanonicalStateCodec(),
            timelineRetentionEntries: 2
        );
        for (var i = 1; i <= 4; i++)
        {
            fixture.PublishInventory(i);
            fixture.PumpUntilIdle();
        }

        var entries = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(entries, Has.Count.EqualTo(2));
        Assert.That(
            entries.Select(entry => entry.Revision.Value),
            Is.Ordered.Ascending,
            "the ring keeps the newest checkpoints"
        );
    }
}
