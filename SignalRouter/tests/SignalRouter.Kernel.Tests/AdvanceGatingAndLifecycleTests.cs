using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class AdvanceGatingAndLifecycleTests
{
    private static CompletionEvidence Applied() => new(KernelFixture._applied, CompletionEvidenceKind.Applied, default);

    [Test]
    public void MaxTurnsIsHonoredAndTheReportIsTruthful()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.Submit("r2");

        var report = fixture.Advance(maxTurns: 1);
        Assert.That(report.TurnsExecuted, Is.EqualTo(1));
        Assert.That(report.WorkRemaining, Is.True);

        fixture.AdvanceUntilIdle();
        var idle = fixture.Advance();
        Assert.That(idle.TurnsExecuted, Is.Zero);
        Assert.That(idle.WorkRemaining, Is.False);
        Assert.That(idle.AwaitingAdapterCompletion, Is.True, "the adopted effect has not completed");
    }

    [Test]
    public void TheDeadlineIsEnforcedWithTheInjectedMonotonicClock()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");

        fixture.Clock._value = 500;
        var report = fixture.Runtime.Advance(new AdvanceBudget(64, deadline: 500, new LogicalTime(fixture.LogicalNow), FramePhase.Update));
        Assert.That(report.TurnsExecuted, Is.Zero, "the deadline had already passed");
        Assert.That(report.WorkRemaining, Is.True);
    }

    [Test]
    public void ANonMonotonicClockFailsFast()
    {
        var fixture = new KernelFixture();
        fixture.Clock._value = 100;
        fixture.Advance();
        fixture.Clock._value = 50;
        AssertEx.Throws<KernelFaultException>(() => fixture.Advance());
    }

    [Test]
    public void ConcurrentAdvancingIsAKernelFault()
    {
        var fixture = new KernelFixture();
        fixture.Executor.OnExecute = _ => AssertEx.Throws<KernelFaultException>(() => fixture.Advance());
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Executor.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void GatingRefusesForeignMutationsVisiblyAndNeverBlocksQueries()
    {
        var fixture = new KernelFixture();
        fixture.Runtime.Control.AcquireExclusiveControl(KernelFixture._agentDomain);
        fixture.Advance();

        var human = fixture.Submit("h1", principal: KernelFixture._human, provenance: Provenance.HumanDirected);
        fixture.AdvanceUntilIdle();
        Assert.That(human.Rejected.Single().Reason, Is.EqualTo(new OutcomeReason("AdmissionGated")));
        Assert.That(fixture.TraceKinds(), Has.Some.StartsWith("HumanIntentBlocked"));

        var owner = fixture.Submit("a1");
        fixture.AdvanceUntilIdle();
        Assert.That(owner.Accepted, Has.Count.EqualTo(1));
        Assert.That(fixture.Query("a1").Kind, Is.EqualTo(QueryAnswerKind.Pending));

        fixture.Runtime.Control.ReleaseExclusiveControl();
        fixture.Advance();
        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(Applied()));
        fixture.AdvanceUntilIdle();
        var humanRetry = fixture.Submit("h2", principal: KernelFixture._human, provenance: Provenance.HumanDirected);
        fixture.AdvanceUntilIdle();
        Assert.That(humanRetry.Accepted, Has.Count.EqualTo(1));
    }

    [Test]
    public void TerminalsExpireOnlyByRetentionAtAdvanceBoundaries()
    {
        var fixture = new KernelFixture(terminalRetention: 50);
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();
        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(Applied()));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Query("r1").Kind, Is.EqualTo(QueryAnswerKind.Terminal));

        fixture.LogicalNow += 100;
        fixture.Advance();
        Assert.That(fixture.Query("r1").Kind, Is.EqualTo(QueryAnswerKind.OutcomeUnknown));
    }

    [Test]
    public void QueriesArePrincipalBound()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.Advance(maxTurns: 1);

        Assert.That(fixture.Query("r1", KernelFixture._agent).Kind, Is.EqualTo(QueryAnswerKind.Pending));
        Assert.That(fixture.Query("r1", KernelFixture._human).Kind, Is.EqualTo(QueryAnswerKind.OutcomeUnknown), "an unauthorized RequestId answers exactly as an unknown id");
    }

    [Test]
    public void AdvanceReportStaysTruthfulWhenALaneIsAdapterBlocked()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Executor.Requests, Has.Count.EqualTo(1), "r1 is adopted and awaiting the adapter's completion");

        fixture.Submit("r2");
        fixture.Advance();
        Assert.That(fixture.Query("r2").Kind, Is.EqualTo(QueryAnswerKind.Pending), "r2 was admitted and is queued behind the blocked lane");

        var report = fixture.Advance();
        Assert.That(report.TurnsExecuted, Is.Zero, "the blocked lane executes nothing");
        Assert.That(report.AwaitingAdapterCompletion, Is.True);
        Assert.That(report.WorkRemaining, Is.False, "queued mutation work behind an adapter-blocked lane is not processable, and the report must not claim otherwise");
    }

    [Test]
    public void UnknownAndUnauthorizedIdsAreIndistinguishable()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.Advance(maxTurns: 1);

        var unknownForAgent = fixture.Query("never-existed", KernelFixture._agent);
        var unauthorized = fixture.Query("r1", KernelFixture._human);
        var unknownForHuman = fixture.Query("never-existed", KernelFixture._human);

        Assert.That(unauthorized, Is.EqualTo(unknownForAgent), "an unauthorized id answers exactly like an unknown id — no existence oracle");
        Assert.That(unknownForHuman, Is.EqualTo(unknownForAgent));
        Assert.That(unauthorized.Kind, Is.EqualTo(QueryAnswerKind.OutcomeUnknown));
    }

    [Test]
    public void TraceLossIsCountedAndGapMarked()
    {
        var fixture = new KernelFixture(traceCapacity: 4);
        for (var i = 0; i < 8; i++)
        {
            fixture.PublishInventory(i);
            fixture.Advance();
        }

        Assert.That(fixture.Runtime.Trace.TotalDropped, Is.GreaterThan(0));
        Assert.That(fixture.TraceKinds(), Has.Some.StartsWith("TraceGap"));
    }

    [Test]
    public void TeardownStrandsPendingWorkAndFencesNewSubmissions()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        var waitObserver = new RecordingWaitObserver();
        fixture.Runtime.Control.ArmWait(KernelFixture._labelExists, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: 1000, waitObserver);
        fixture.AdvanceUntilIdle();
        var oldPermit = fixture.Executor.Requests.Single().Permit;
        var staleSink = fixture.Executor.Sink; // 切り離されたアダプターが、古い参照を持ち続けているケースです

        fixture.Runtime.Control.TearDownIncarnation();
        fixture.AdvanceUntilIdle();

        Assert.That(fixture.Query("r1").Kind, Is.EqualTo(QueryAnswerKind.OutcomeUnknown));
        Assert.That(waitObserver.Resolutions.Single().Resolution, Is.EqualTo(PredicateResolution.Cancelled));

        var late = fixture.Submit("r2");
        fixture.Advance();
        Assert.That(late.Rejected.Single().Reason, Is.EqualTo(OutcomeReason.IncarnationMismatch));

        staleSink.ReportCompletion(new SideEffectCompletion(oldPermit, SideEffectResolution.Succeeded(Applied())));
        fixture.Advance();
        Assert.That(fixture.Query("r1").Kind, Is.EqualTo(QueryAnswerKind.OutcomeUnknown));
    }
}
