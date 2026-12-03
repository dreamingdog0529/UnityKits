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

public sealed class InteractionMachineTests
{
    private static CompletionEvidence Applied() => new(KernelFixture._applied, CompletionEvidenceKind.Applied, default);

    [Test]
    public void AHappyPathTerminatesSucceeded()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Executor.Requests, Has.Count.EqualTo(1));
        Assert.That(fixture.Query("r1").Kind, Is.EqualTo(QueryAnswerKind.Pending));

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(Applied()));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));
    }

    [Test]
    public void ValidatingRejectsAnUnavailableCapability()
    {
        var fixture = new KernelFixture(start: false);
        fixture.Runtime.Start(fixture.Executor);
        var observer = fixture.Submit("r1");
        fixture.Advance(maxTurns: 1); // 受け付けだけを行います

        var receipt = new RecordingRegistrationObserver();
        fixture.Runtime.Registry.SetCapabilityAvailability(fixture.SaveNode, KernelFixture._invoke, available: false, receipt);
        fixture.AdvanceUntilIdle();

        Assert.That(receipt.Receipt!.Succeeded, Is.True);
        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Rejected(OutcomeReason.CapabilityUnavailable)));
        Assert.That(observer.Rejected, Is.Empty, "a dispatch rejection is not an admission answer");
        Assert.That(fixture.Executor.Requests, Is.Empty, "no permit, zero effects");
    }

    [Test]
    public void ValidatingRejectsAFailedPrecondition()
    {
        var precondition = new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("nodes/save/attributes/label"), ComparisonOperator.Eq, PredicateOperand.Of("Ready"))) }));
        var fixture = new KernelFixture(invokePrecondition: precondition);
        var observer = fixture.Submit("r1");
        fixture.AdvanceUntilIdle();

        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Rejected(OutcomeReason.PreconditionFailed)));
        Assert.That(observer.Rejected, Is.Empty, "a dispatch rejection is not an admission answer");
        Assert.That(fixture.Executor.Requests, Is.Empty);
    }

    [Test]
    public void AdoptionRefusalIsAFaultedTerminalNotARejection()
    {
        var fixture = new KernelFixture();
        fixture.Executor.Behavior = ScriptedExecutor.Mode.Refuse;
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();

        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Faulted)));
    }

    [Test]
    public void AnExecutorThrowIsPossiblyEffectedFaulted()
    {
        var fixture = new KernelFixture();
        fixture.Executor.Behavior = ScriptedExecutor.Mode.Throw;
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();

        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Faulted)));
    }

    [Test]
    public void NestedSubmissionDuringTheExecutorCallIsReentrantDispatch()
    {
        var fixture = new KernelFixture();
        RecordingObserver? nested = null;
        fixture.Executor.OnExecute = _ => nested = fixture.Submit("nested");
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();

        Assert.That(nested!.Rejected.Single().Reason, Is.EqualTo(OutcomeReason.ReentrantDispatch));
    }

    [Test]
    public void APostconditionDeterminesTheTerminal()
    {
        var postcondition = new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("nodes/save/attributes/label"), ComparisonOperator.Eq, PredicateOperand.Of("Saved"))) }));
        var failing = new KernelFixture(invokePostcondition: postcondition);
        failing.Submit("r1");
        failing.AdvanceUntilIdle();
        failing.Executor.CompleteLast(SideEffectResolution.Succeeded(Applied()));
        failing.AdvanceUntilIdle();
        Assert.That(failing.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Faulted)));

        var satisfied = new KernelFixture(invokePostcondition: postcondition);
        satisfied.Executor.OnExecute = _ => satisfied.Runtime.Registry.UpdateAttributes(satisfied.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard) }), observer: null);
        satisfied.Submit("r1");
        satisfied.AdvanceUntilIdle();
        satisfied.Executor.CompleteLast(SideEffectResolution.Succeeded(Applied()));
        satisfied.AdvanceUntilIdle();
        Assert.That(satisfied.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));
    }

    [Test]
    public void AtMostOneMutationIsActiveAndOrderIsPreserved()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.Submit("r2");
        fixture.AdvanceUntilIdle();

        Assert.That(fixture.Executor.Requests, Has.Count.EqualTo(1), "the lane is held");
        Assert.That(fixture.Executor.Requests[0].Permit.Request, Is.EqualTo(new RequestId("r1")));

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(Applied()));
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Executor.Requests, Has.Count.EqualTo(2));
        Assert.That(fixture.Executor.Requests[1].Permit.Request, Is.EqualTo(new RequestId("r2")));
    }

    [Test]
    public void EvidenceCoordinationGatesThePermit()
    {
        var coordinator = new ScriptedCoordinator { PermitAnswer = EvidenceReadiness.Pending };
        var fixture = new KernelFixture(coordinator: coordinator);
        fixture.Submit("r1");
        var report = fixture.Advance();
        Assert.That(fixture.Executor.Requests, Is.Empty, "no permit while evidence is pending");
        Assert.That(report.WorkRemaining, Is.True, "the kernel honestly awaits evidence readiness");

        coordinator.PermitAnswer = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Executor.Requests, Has.Count.EqualTo(1));

        var faulting = new ScriptedCoordinator { PermitAnswer = EvidenceReadiness.Fault };
        var faulted = new KernelFixture(coordinator: faulting);
        faulted.Submit("r1");
        faulted.AdvanceUntilIdle();
        Assert.That(faulted.Executor.Requests, Is.Empty);
        Assert.That(faulted.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Faulted)));
    }
}

internal sealed class ScriptedCoordinator : IEvidenceCoordinator
{
    internal EvidenceReadiness AdmissionAnswer { get; set; } = EvidenceReadiness.Ready;

    internal EvidenceReadiness PermitAnswer { get; set; } = EvidenceReadiness.Ready;

    internal EvidenceReadiness TerminalAnswer { get; set; } = EvidenceReadiness.Ready;

    internal System.Collections.Generic.List<AdmissionEvidence> Admissions { get; } = new();

    internal System.Collections.Generic.List<TerminalEvidence> Terminals { get; } = new();

    public EvidenceReadiness PrepareAdmissionEvidence(AdmissionEvidence evidence)
    {
        if (AdmissionAnswer == EvidenceReadiness.Ready)
        {
            Admissions.Add(evidence);
        }

        return AdmissionAnswer;
    }

    public EvidenceReadiness PrepareEffectPermit(PermitEvidence evidence) => PermitAnswer;

    public EvidenceReadiness CommitTerminalEvidence(TerminalEvidence evidence)
    {
        if (TerminalAnswer == EvidenceReadiness.Ready)
        {
            Terminals.Add(evidence);
        }

        return TerminalAnswer;
    }
}

internal sealed class RecordingRegistrationObserver : IRegistrationObserver
{
    internal RegistrationReceipt? Receipt { get; private set; }

    public void OnCompleted(RegistrationReceipt receipt) => Receipt = receipt;
}
