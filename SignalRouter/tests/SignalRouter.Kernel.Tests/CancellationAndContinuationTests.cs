using System.Collections.Immutable;
using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter.AdapterSdk;
using UnityKits.SignalRouter.Contracts;
using UnityKits.SignalRouter.Kernel;

namespace UnityKits.SignalRouter.Kernel.Tests;

public sealed class CancellationAndContinuationTests
{
    private static readonly string[] _openedOnly = new[] { "Opened" };
    private static readonly string[] _openedClosed = new[] { "Opened", "Closed" };

    private static CompletionEvidence Applied() => new(KernelFixture._applied, CompletionEvidenceKind.Applied, default);

    [Test]
    public void CancellingAQueuedInteractionIsAlwaysBeforeEffect()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.Submit("r2");
        fixture.PumpUntilIdle(); // r1 は実行中、r2 はキュー待ちの状態です

        fixture.Runtime.Control.RequestCancel(new RequestId("r2"));
        fixture.Pump();
        fixture.Executor.CompleteLast(EffectResolution.Succeeded(Applied()));
        fixture.PumpUntilIdle();

        Assert.That(fixture.Query("r2"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Cancelled)));
        Assert.That(fixture.Executor.Requests.Select(r => r.Permit.Request), Is.EqualTo(new[] { new RequestId("r1") }), "the cancelled queued interaction never reached the executor");
    }

    [Test]
    public void CancellingBeforeThePermitTerminatesWithoutTheExecutor()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.Pump(maxTurns: 1); // 受け付け済みですが、まだ実行中ではありません

        fixture.Runtime.Control.RequestCancel(new RequestId("r1"));
        fixture.PumpUntilIdle();

        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Cancelled)));
        Assert.That(fixture.Executor.Requests, Is.Empty);
    }

    [Test]
    public void CancellingAfterThePermitIsCooperative()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.PumpUntilIdle(); // 引き受け済みで、完了を待っている状態です

        fixture.Runtime.Control.RequestCancel(new RequestId("r1"));
        fixture.PumpUntilIdle();
        Assert.That(fixture.Executor.CancelRequests, Has.Count.EqualTo(1));
        Assert.That(fixture.Query("r1").Kind, Is.EqualTo(QueryAnswerKind.Pending), "the effect still completes exactly once");

        fixture.Executor.CompleteLast(EffectResolution.Cancelled(CancellationPhase.DuringEffect, "Honored"));
        fixture.PumpUntilIdle();
        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Cancelled)));
    }

    [Test]
    public void ContinuationsAreAdmittedOnlyAfterTheParentTerminal()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.PumpUntilIdle();

        fixture.Executor.CompleteLast(EffectResolution.Succeeded(Applied()), ImmutableArray.CreateRange(new[] { new ContinuationRequest(KernelFixture._invoke, TargetReference.ForKey(new AuthorKey("save")), InvocationPayload.Empty) }));
        fixture.PumpUntilIdle();

        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));
        Assert.That(fixture.Query("continuation-1-0").Kind, Is.EqualTo(QueryAnswerKind.Pending));

        var childAdmission = fixture.Runtime.Trace.Snapshot().Where(e => e.Kind == EventKind.Admitted).Single(e => e.Request!.Value.Equals(new RequestId("continuation-1-0")));
        Assert.That(childAdmission.Order!.Value, Is.EqualTo(new LogicalOrder(2)));
        Assert.That(childAdmission.Causation, Is.EqualTo(EventCausation.OfRequest(new RequestId("r1"))));

        fixture.Executor.CompleteLast(EffectResolution.Succeeded(Applied()));
        fixture.PumpUntilIdle();
        Assert.That(fixture.Query("continuation-1-0"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));
    }

    [Test]
    public void ContinuationIdsAreKernelNamespacedAndNeverCallerDerived()
    {
        var fixture = new KernelFixture();
        fixture.Submit("caller-chosen-name");
        fixture.PumpUntilIdle();

        var continuations = ImmutableArray.CreateRange(new[] { new ContinuationRequest(KernelFixture._invoke, TargetReference.ForKey(new AuthorKey("save")), InvocationPayload.Empty), new ContinuationRequest(KernelFixture._invoke, TargetReference.ForKey(new AuthorKey("save")), InvocationPayload.Empty) });
        fixture.Executor.CompleteLast(EffectResolution.Succeeded(Applied()), continuations);
        fixture.PumpUntilIdle();

        Assert.That(fixture.Query("continuation-1-0").Kind, Is.EqualTo(QueryAnswerKind.Pending), "the first child is named from the parent's LogicalOrder (1) and its ordinal, not from the caller's id");
        Assert.That(fixture.Query("continuation-1-1").Kind, Is.EqualTo(QueryAnswerKind.Pending));
        Assert.That(fixture.Query("caller-chosen-name-0").Kind, Is.EqualTo(QueryAnswerKind.OutcomeUnknown), "no child id is derived from the caller-chosen parent id");

        var requestsBefore = fixture.Executor.Requests.Count;
        var duplicate = fixture.Submit("continuation-1-0");
        fixture.PumpUntilIdle();
        Assert.That(duplicate.Accepted, Has.Count.EqualTo(1), "a caller submission hitting a continuation id is answered explicitly as the duplicate it is, never silently swallowed");
        Assert.That(fixture.Executor.Requests.Count, Is.EqualTo(requestsBefore), "the duplicate hit does not execute the child a second time");
    }

    [Test]
    public void StalledSubmissionRemainsCancellableWhileEvidenceIsInFlight()
    {
        var coordinator = new ScriptedCoordinator { AdmissionAnswer = EvidenceReadiness.Pending };
        var fixture = new KernelFixture(coordinator: coordinator);
        fixture.Submit("r-1");
        fixture.Pump(maxTurns: 4);
        Assert.That(fixture.Executor.Requests, Is.Empty, "the admission is stalled at E2 Pending");

        fixture.Runtime.Control.RequestCancel(new RequestId("r-1"));
        coordinator.AdmissionAnswer = EvidenceReadiness.Ready;
        fixture.PumpUntilIdle();

        Assert.That(fixture.Query("r-1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Cancelled)), "the cancellation window stays open while the E2 answer is in flight");
        Assert.That(fixture.Executor.Requests, Is.Empty, "the stalled, cancelled admission never reaches the executor");
        Assert.That(coordinator.Terminals.Single().Cancellation!.Phase, Is.EqualTo(CancellationPhase.BeforeEffect));
    }

    [Test]
    public void ContinuationAdmittedDuringClosingDrainingIsAnArtifactMember()
    {
        var coordinator = new RecordingStateMachineTests.ScriptedRecordingCoordinator();
        var fixture = new KernelFixture(coordinator: coordinator, codec: new TestCanonicalStateCodec(), start: false);
        fixture.Runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(new ViewContractRef(new ViewContractId("record-standard"), new ContractVersion(1, 0)), ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Runtime.Start(fixture.Executor);

        var observer = new RecordingLifecycleObserver();
        var recording = fixture.Runtime.Recording.OpenRecording(new RecordingOpenRequest(new ReplayComparisonProfileRef(new ReplayComparisonProfileId("strict"), new ContractVersion(1, 0)), new ViewContractRef(new ViewContractId("record-standard"), new ContractVersion(1, 0)), "root", new RedactionPolicyId("default-redaction")), observer);
        fixture.PumpUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_openedOnly));

        fixture.Submit("r-1");
        fixture.PumpUntilIdle();

        fixture.Runtime.Recording.CloseRecording(recording, observer);
        fixture.Pump();
        Assert.That(observer.Answers, Is.EqualTo(_openedOnly), "the close fence is draining the in-flight parent");

        var continuations = ImmutableArray.CreateRange(new[] { new ContinuationRequest(KernelFixture._invoke, TargetReference.ForKey(new AuthorKey("save")), InvocationPayload.Empty) });
        fixture.Executor.CompleteLast(EffectResolution.Succeeded(Applied()), continuations);
        fixture.Pump();
        fixture.Pump();

        Assert.That(coordinator.Terminals, Has.Count.EqualTo(1), "only the parent's terminal has committed");
        Assert.That(observer.Answers, Is.EqualTo(_openedOnly), "the child admitted during ClosingDraining is a fence member, so E7 still waits for it");

        fixture.Executor.CompleteLast(EffectResolution.Succeeded(Applied()));
        fixture.PumpUntilIdle();

        Assert.That(observer.Answers, Is.EqualTo(_openedClosed));
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.True);
        Assert.That(coordinator.Terminals, Has.Count.EqualTo(2), "the child's terminal committed into the artifact before E7");
        Assert.That(coordinator.Terminals[1].Request, Is.EqualTo(new RequestId("continuation-1-0")));
    }

    private sealed class RecordingLifecycleObserver : IRecordingObserver
    {
        internal System.Collections.Generic.List<string> Answers { get; } = new();

        internal RecordingCloseReason? ClosedReason { get; private set; }

        public void OnOpened(OperationId recording) => Answers.Add("Opened");

        public void OnOpenRefused(OperationId recording, string reasonCode) => Answers.Add("OpenRefused:" + reasonCode);

        public void OnClosed(OperationId recording, RecordingCloseReason reason)
        {
            ClosedReason = reason;
            Answers.Add("Closed");
        }

        public void OnFailed(OperationId recording, string reasonCode) => Answers.Add("Failed:" + reasonCode);
    }

    [Test]
    public void AContinuationLimitViolationHonorsNothing()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.PumpUntilIdle();

        var tooMany = new ContinuationRequest[33];
        for (var i = 0; i < tooMany.Length; i++)
        {
            tooMany[i] = new ContinuationRequest(KernelFixture._invoke, TargetReference.ForKey(new AuthorKey("save")), InvocationPayload.Empty);
        }

        fixture.Executor.CompleteLast(EffectResolution.Succeeded(Applied()), ImmutableArray.CreateRange(tooMany));
        fixture.PumpUntilIdle();

        Assert.That(fixture.Query("continuation-1-0").Kind, Is.EqualTo(QueryAnswerKind.OutcomeUnknown));
        Assert.That(fixture.TraceKinds(), Has.Some.Contains("ContinuationLimitExceeded"));
    }
}
