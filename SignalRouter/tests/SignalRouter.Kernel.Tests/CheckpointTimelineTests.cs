using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class CheckpointTimelineTests
{
    private static readonly Principal _recorder = new(Principal.WellKnownKinds.TestHarness, "recorder");

    [Test]
    public void WithoutACodecTheTimelineStaysInert()
    {
        var fixture = new KernelFixture();
        fixture.PublishInventory(1);
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Runtime.Timeline.Snapshot(_recorder), Is.Empty);
    }

    [Test]
    public void TimelineReadingIsPrincipalBoundDefaultDeny()
    {
        var fixture = new KernelFixture(codec: new TestDeterministicStateCodec());
        fixture.PublishInventory(1);
        fixture.AdvanceUntilIdle();

        Assert.That(fixture.Runtime.Timeline.Snapshot(_recorder), Is.Not.Empty);
        Assert.That(fixture.Runtime.Timeline.Snapshot(KernelFixture._agent), Is.Empty, "record-view ContentIds never reach an agent-domain reader");
        Assert.That(fixture.Runtime.Timeline.Snapshot(new Principal("UnknownKind", "nobody")), Is.Empty, "an unbound principal answers exactly as an empty timeline");
    }

    [Test]
    public void RevisionAdvancesProduceCheckpointsWithCausationMetadata()
    {
        var fixture = new KernelFixture(codec: new TestDeterministicStateCodec());
        fixture.Executor.OnExecute = _ => fixture.Runtime.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard) }), observer: null);
        fixture.AdvanceUntilIdle();

        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();
        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture._applied, CompletionEvidenceKind.Applied, default)));
        fixture.AdvanceUntilIdle();

        var afterEffect = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(afterEffect, Is.Not.Empty);
        Assert.That(afterEffect[^1].CausingOrder, Is.EqualTo(new LogicalOrder(1)), "the entry at the terminal's watermark cites the interaction's order");

        fixture.PublishInventory(5);
        fixture.AdvanceUntilIdle();
        var afterPublication = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(afterPublication[^1].CausingOrder, Is.Null);
        Assert.That(afterPublication[^1].Revision.Value, Is.GreaterThan(afterEffect[^1].Revision.Value));
        Assert.That(afterPublication.Select(entry => entry.EntrySequence), Is.Ordered.Ascending, "the deterministic per-feed entry sequence");
    }

    [Test]
    public void ABudgetStarvedAdvanceRecordsAGapAndTheNextCheckpointResyncs()
    {
        var view = new ViewContractRef(new ViewContractId("agent-standard"), new ContractVersion(1, 0));
        var fixture = new KernelFixture(codec: new TestDeterministicStateCodec(), observationBudgetNodes: 1, start: false);
        fixture.Runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(view, ViewFamily.Agent, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Runtime.Start(fixture.Executor);
        fixture.PublishInventory(1);
        fixture.AdvanceUntilIdle();
        var baseline = fixture.Runtime.Timeline.Snapshot(_recorder).Length;

        var observer = new RecordingSnapshotObserver();
        fixture.Runtime.Control.RequestSnapshot(view, KernelFixture._agent, "root", observer);
        fixture.PublishInventory(2);
        fixture.Advance();
        Assert.That(observer.Pinned, Has.Count.EqualTo(1), "the snapshot consumed the pump budget");
        Assert.That(fixture.Runtime.Timeline.Snapshot(_recorder).Length, Is.EqualTo(baseline), "no checkpoint could be retained this pump — the advance is a gap");

        fixture.PublishInventory(3);
        fixture.AdvanceUntilIdle();
        var entries = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(entries.Length, Is.GreaterThan(baseline));
        Assert.That(entries[^1].AfterGap, Is.True, "the resynchronizing checkpoint carries the mark");
    }

    private sealed class ThrowingCodec : IDeterministicStateCodec
    {
        public CanonicalStateResult Encode(ObservationMaterialization materialization) => throw new System.InvalidOperationException("codec exploded");
    }

    [Test]
    public void AThrowingCodecNeverSuppressesTheTrueTerminal()
    {
        var fixture = new KernelFixture(codec: new ThrowingCodec());
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();
        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture._applied, CompletionEvidenceKind.Applied, default)));
        fixture.AdvanceUntilIdle();

        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));
        Assert.That(fixture.TraceKinds(), Has.Some.Contains("AfterBasisUnavailable"));
        Assert.That(fixture.Runtime.RecordObservation.TryGetAfterMaterialization(new RequestId("r1"), out _), Is.False, "no basis was retained — honest absence, never a crash");
    }

    [Test]
    public void AThrowingCodecReportsTheExceptionToTheKernelLogger()
    {
        var logger = new CaptureKernelLogger();
        var fixture = new KernelFixture(codec: new ThrowingCodec(), logger: logger);
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();
        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture._applied, CompletionEvidenceKind.Applied, default)));
        fixture.AdvanceUntilIdle();

        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)), "the terminal is unchanged by the codec failure");
        Assert.That(logger.Exceptions, Has.Some.TypeOf<InvalidOperationException>(), "the swallowed codec exception reaches the logger seam");
    }

    private sealed class CaptureKernelLogger : ILogger<KernelRuntime>
    {
        public readonly List<Exception> Exceptions = new List<Exception>();

        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception != null)
            {
                Exceptions.Add(exception);
            }
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new NullScope();

            public void Dispose() { }
        }
    }

    [Test]
    public void TheFeedNeverRunsPastTheAdvanceDeadlineAndRetriesLater()
    {
        var fixture = new KernelFixture(codec: new TestDeterministicStateCodec());
        fixture.AdvanceUntilIdle();
        var baseline = fixture.Runtime.Timeline.Snapshot(_recorder).Length;

        fixture.PublishInventory(1);
        fixture.Clock._value = 10;
        fixture.Runtime.Advance(new AdvanceBudget(maxTurns: 64, deadline: 5, new LogicalTime(fixture.LogicalNow), FramePhase.Update));
        Assert.That(fixture.Runtime.Timeline.Snapshot(_recorder).Length, Is.EqualTo(baseline), "no checkpoint work past the deadline");

        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Runtime.Timeline.Snapshot(_recorder).Length, Is.GreaterThan(baseline), "the unobserved revision is checkpointed at the next pump without another mutation");
    }

    [Test]
    public void ASkippedRevisionIsRetriedWithoutAnotherMutation()
    {
        var view = new ViewContractRef(new ViewContractId("agent-standard"), new ContractVersion(1, 0));
        var fixture = new KernelFixture(codec: new TestDeterministicStateCodec(), observationBudgetNodes: 1, start: false);
        fixture.Runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(view, ViewFamily.Agent, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Runtime.Start(fixture.Executor);
        fixture.PublishInventory(1);
        fixture.AdvanceUntilIdle();
        var baseline = fixture.Runtime.Timeline.Snapshot(_recorder).Length;

        var observer = new RecordingSnapshotObserver();
        fixture.Runtime.Control.RequestSnapshot(view, KernelFixture._agent, "root", observer);
        fixture.PublishInventory(2);
        fixture.Advance();
        Assert.That(fixture.Runtime.Timeline.Snapshot(_recorder).Length, Is.EqualTo(baseline));

        fixture.Advance();
        var entries = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(entries.Length, Is.GreaterThan(baseline), "retried against the fresh budget");
        Assert.That(entries[^1].AfterGap, Is.True);
    }

    [Test]
    public void MixedCausesInOneAdvanceNeverMisattributeASourceAdvance()
    {
        var failingPrecondition = new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("nodes/save/attributes/label"), ComparisonOperator.Eq, PredicateOperand.Of("NeverThisValue"))) }));
        var fixture = new KernelFixture(codec: new TestDeterministicStateCodec(), invokePrecondition: failingPrecondition);
        fixture.AdvanceUntilIdle();

        fixture.Submit("r1");
        fixture.PublishInventory(1);
        fixture.AdvanceUntilIdle();

        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Rejected(OutcomeReason.PreconditionFailed)));
        var entries = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(entries[^1].CausingOrder, Is.Null, "the advance was the publication's; the rejected interaction mutated nothing");
    }

    [Test]
    public void ASelfEvictedCheckpointIsAGapNotASilentSuccess()
    {
        var fixture = new KernelFixture(codec: new TestDeterministicStateCodec(), timelineRetentionBytes: 450);
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Runtime.Timeline.Snapshot(_recorder), Is.Not.Empty, "the small world fits");

        fixture.Runtime.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of(new string('x', 600)), Sensitivity.Standard) }), observer: null);
        fixture.AdvanceUntilIdle();
        var afterBig = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(afterBig.All(entry => entry.Revision.Value < 100) && afterBig.Length <= 1, Is.True, "the oversized checkpoint never pretends to be retained");

        fixture.Runtime.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("small"), Sensitivity.Standard) }), observer: null);
        fixture.AdvanceUntilIdle();
        var entries = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(entries[^1].AfterGap, Is.True, "the resynchronizing checkpoint carries the mark");
    }

    [Test]
    public void RetentionKeepsTheNewestEntriesOnly()
    {
        var fixture = new KernelFixture(codec: new TestDeterministicStateCodec(), timelineRetentionEntries: 2);
        for (var i = 1; i <= 4; i++)
        {
            fixture.PublishInventory(i);
            fixture.AdvanceUntilIdle();
        }

        var entries = fixture.Runtime.Timeline.Snapshot(_recorder);
        Assert.That(entries, Has.Length.EqualTo(2));
        Assert.That(entries.Select(entry => entry.Revision.Value), Is.Ordered.Ascending, "the ring keeps the newest checkpoints");
    }
}
