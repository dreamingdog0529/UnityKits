using System.Collections.Immutable;
using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class AdmissionTests
{
    [Test]
    public void AdmissionIsExplicitlyAcknowledged()
    {
        var fixture = new KernelFixture();
        var observer = fixture.Submit("r1");
        Assert.That(observer.Accepted, Is.Empty, "acceptance happens at adoption, not enqueue");

        fixture.Advance(maxTurns: 1);
        Assert.That(observer.Accepted, Is.EqualTo(new[] { new RequestId("r1") }));
        Assert.That(fixture.Query("r1").Kind, Is.EqualTo(QueryAnswerKind.Pending));
    }

    [Test]
    public void DuplicateSubmissionsAreIdempotentByFingerprint()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.Advance(maxTurns: 1);

        var duplicate = fixture.Submit("r1");
        fixture.Advance(maxTurns: 1);
        Assert.That(duplicate.Accepted, Has.Count.EqualTo(1));
        Assert.That(duplicate.Rejected, Is.Empty);

        var conflicting = fixture.Submit("r1", targetKey: "save", payload: new InvocationPayload(ImmutableArray<NamedField>.Empty));
        _ = conflicting; // スキーマが空なのでそのままだと同一になってしまいます。target で違いを作ります。
        var conflictObserver = fixture.Submit("r1", targetKey: "secret");
        fixture.Advance(maxTurns: 4);
        Assert.That(conflictObserver.Rejected.Single().Reason, Is.EqualTo(OutcomeReason.TargetNotFound), "a hidden target conceals before dedup can conflict");
    }

    [Test]
    public void MutationOverflowRefusesAdmissionWithCapacityExhausted()
    {
        var fixture = new KernelFixture(mutationCapacity: 1);
        fixture.Submit("r1");
        var overflow = fixture.Submit("r2");
        Assert.That(overflow.Rejected.Single().Reason, Is.EqualTo(OutcomeReason.CapacityExhausted));
    }

    [Test]
    public void RecoveryIndexCapacityRefusesNewAdmissions()
    {
        var fixture = new KernelFixture(pendingCapacity: 1);
        fixture.Submit("r1");
        fixture.Advance(maxTurns: 1);

        var refused = fixture.Submit("r2");
        fixture.Advance(maxTurns: 1);
        Assert.That(refused.Rejected.Single().Reason, Is.EqualTo(OutcomeReason.CapacityExhausted));
    }

    [Test]
    public void UnregisteredAndHiddenTargetsAreObservationallyIdentical()
    {
        var fixture = new KernelFixture();

        var ghost = fixture.Submit("g1", targetKey: "ghost");
        fixture.Advance(maxTurns: 1);
        var hidden = fixture.Submit("h1", targetKey: "secret");
        fixture.Advance(maxTurns: 1);

        Assert.That(ghost.Rejected.Single().Reason, Is.EqualTo(OutcomeReason.TargetNotFound));
        Assert.That(hidden.Rejected.Single().Reason, Is.EqualTo(OutcomeReason.TargetNotFound));
        Assert.That(fixture.Query("g1").Kind, Is.EqualTo(QueryAnswerKind.OutcomeUnknown));
        Assert.That(fixture.Query("h1").Kind, Is.EqualTo(QueryAnswerKind.OutcomeUnknown));
        Assert.That(fixture.TraceKinds().Count(kind => kind.StartsWith("Admitted", StringComparison.Ordinal)), Is.Zero, "neither leaves a trace footprint");

        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();
        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture._applied, CompletionEvidenceKind.Applied, default)));
        fixture.AdvanceUntilIdle();
        var admittedEvent = fixture.Runtime.Trace.Snapshot().Single(e => e.Kind == EventKind.Admitted);
        Assert.That(admittedEvent.Order, Is.EqualTo(new LogicalOrder(1)));
    }

    [Test]
    public void AnUnboundPrincipalSeesNothing()
    {
        var fixture = new KernelFixture();
        var unbound = fixture.Submit("u1", principal: new Principal("UnknownKind", "x"));
        fixture.Advance(maxTurns: 1);
        Assert.That(unbound.Rejected.Single().Reason, Is.EqualTo(OutcomeReason.TargetNotFound));
    }
}
