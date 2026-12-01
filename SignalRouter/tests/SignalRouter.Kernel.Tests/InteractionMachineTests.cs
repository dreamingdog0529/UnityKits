using System.Linq;
using NUnit.Framework;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel.Tests;

public sealed class InteractionMachineTests
{
    private static CompletionEvidence Applied() =>
        new(KernelFixture._applied, CompletionEvidenceKind.Applied, default);

    [Test]
    public void AHappyPathTerminatesSucceeded()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.PumpUntilIdle();
        Assert.That(fixture.Executor.Requests, Has.Count.EqualTo(1));
        Assert.That(fixture.Query("r1").Kind, Is.EqualTo(QueryAnswerKind.Pending));

        fixture.Executor.CompleteLast(EffectResolution.Succeeded(Applied()));
        fixture.PumpUntilIdle();
        Assert.That(
            fixture.Query("r1"),
            Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded))
        );
    }

    [Test]
    public void ValidatingRejectsAnUnavailableCapability()
    {
        var fixture = new KernelFixture(start: false);
        fixture.Runtime.Start(fixture.Executor);
        var observer = fixture.Submit("r1");
        fixture.Pump(maxTurns: 1); // 受け付けだけを行います

        var receipt = new RecordingRegistrationObserver();
        fixture.Runtime.Registry.SetCapabilityAvailability(
            fixture.SaveNode,
            KernelFixture._invoke,
            available: false,
            receipt
        );
        fixture.PumpUntilIdle();

        Assert.That(receipt.Receipt!.Succeeded, Is.True);
        Assert.That(
            fixture.Query("r1"),
            Is.EqualTo(QueryAnswer.Rejected(RejectionReason.CapabilityUnavailable))
        );
        Assert.That(observer.Rejected, Is.Empty, "a dispatch rejection is not an admission answer");
        Assert.That(fixture.Executor.Requests, Is.Empty, "no permit, zero effects");
    }

    [Test]
    public void ValidatingRejectsAFailedPrecondition()
    {
        // 事前条件として、ラベルは "Ready" でないといけません。今は "Save" になっています。
        var precondition = new PredicateDefinition(
            ValueArray<PredicateClause>.From(
                new[]
                {
                    new PredicateClause(
                        new ClauseId("c0"),
                        new ComparisonExpression(
                            new FieldPath("nodes/save/attributes/label"),
                            ComparisonOperator.Eq,
                            PredicateOperand.Of("Ready")
                        )
                    ),
                }
            )
        );
        var fixture = new KernelFixture(invokePrecondition: precondition);
        var observer = fixture.Submit("r1");
        fixture.PumpUntilIdle();

        Assert.That(
            fixture.Query("r1"),
            Is.EqualTo(QueryAnswer.Rejected(RejectionReason.PreconditionFailed))
        );
        Assert.That(observer.Rejected, Is.Empty, "a dispatch rejection is not an admission answer");
        Assert.That(fixture.Executor.Requests, Is.Empty);
    }

    [Test]
    public void AdoptionRefusalIsAFaultedTerminalNotARejection()
    {
        // ADR 0010 のとおり、許可はすでに出ているので、拒否は effectStarted = false の
        // Faulted になります。Rejected にはなりません。
        var fixture = new KernelFixture();
        fixture.Executor.Behavior = ScriptedExecutor.Mode.Refuse;
        fixture.Submit("r1");
        fixture.PumpUntilIdle();

        Assert.That(
            fixture.Query("r1"),
            Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Faulted))
        );
    }

    [Test]
    public void AnExecutorThrowIsPossiblyEffectedFaulted()
    {
        var fixture = new KernelFixture();
        fixture.Executor.Behavior = ScriptedExecutor.Mode.Throw;
        fixture.Submit("r1");
        fixture.PumpUntilIdle();

        Assert.That(
            fixture.Query("r1"),
            Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Faulted))
        );
    }

    [Test]
    public void NestedSubmissionDuringTheExecutorCallIsReentrantDispatch()
    {
        var fixture = new KernelFixture();
        RecordingObserver? nested = null;
        fixture.Executor.OnExecute = _ => nested = fixture.Submit("nested");
        fixture.Submit("r1");
        fixture.PumpUntilIdle();

        Assert.That(
            nested!.Rejected.Single().Reason,
            Is.EqualTo(RejectionReason.ReentrantDispatch)
        );
    }

    [Test]
    public void APostconditionDeterminesTheTerminal()
    {
        // 事後条件は label == "Saved" です。エフェクトがそれを変えないので、ターミナルは
        // Faulted(CompletionPostconditionNotSatisfied) になります
        // （verification.md §3.4）。
        var postcondition = new PredicateDefinition(
            ValueArray<PredicateClause>.From(
                new[]
                {
                    new PredicateClause(
                        new ClauseId("c0"),
                        new ComparisonExpression(
                            new FieldPath("nodes/save/attributes/label"),
                            ComparisonOperator.Eq,
                            PredicateOperand.Of("Saved")
                        )
                    ),
                }
            )
        );
        var failing = new KernelFixture(invokePostcondition: postcondition);
        failing.Submit("r1");
        failing.PumpUntilIdle();
        failing.Executor.CompleteLast(EffectResolution.Succeeded(Applied()));
        failing.PumpUntilIdle();
        Assert.That(
            failing.Query("r1"),
            Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Faulted))
        );

        // エフェクトが完了前に属性を更新してくれれば、うまくいきます。
        var satisfied = new KernelFixture(invokePostcondition: postcondition);
        satisfied.Executor.OnExecute = _ =>
            satisfied.Runtime.Registry.UpdateAttributes(
                satisfied.SaveNode,
                ValueArray<NodeAttribute>.From(
                    new[]
                    {
                        new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard),
                    }
                ),
                observer: null
            );
        satisfied.Submit("r1");
        satisfied.PumpUntilIdle();
        satisfied.Executor.CompleteLast(EffectResolution.Succeeded(Applied()));
        satisfied.PumpUntilIdle();
        Assert.That(
            satisfied.Query("r1"),
            Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded))
        );
    }

    [Test]
    public void AtMostOneMutationIsActiveAndOrderIsPreserved()
    {
        var fixture = new KernelFixture();
        fixture.Submit("r1");
        fixture.Submit("r2");
        fixture.PumpUntilIdle();

        Assert.That(fixture.Executor.Requests, Has.Count.EqualTo(1), "the lane is held");
        Assert.That(fixture.Executor.Requests[0].Permit.Request, Is.EqualTo(new RequestId("r1")));

        fixture.Executor.CompleteLast(EffectResolution.Succeeded(Applied()));
        fixture.PumpUntilIdle();
        Assert.That(fixture.Executor.Requests, Has.Count.EqualTo(2));
        Assert.That(fixture.Executor.Requests[1].Permit.Request, Is.EqualTo(new RequestId("r2")));
    }

    [Test]
    public void EvidenceCoordinationGatesThePermit()
    {
        // ADR 0010 のとおり、許可は PrepareEffectPermit が Ready と答えてから発行されます。
        // Pending のあいだはインタラクションが止まり、Fault はエフェクト前の証拠の
        // 失敗を表します。
        var coordinator = new ScriptedCoordinator { PermitAnswer = EvidenceReadiness.Pending };
        var fixture = new KernelFixture(coordinator: coordinator);
        fixture.Submit("r1");
        var report = fixture.Pump();
        Assert.That(fixture.Executor.Requests, Is.Empty, "no permit while evidence is pending");
        Assert.That(report.WorkRemaining, Is.True, "the kernel honestly awaits evidence readiness");

        coordinator.PermitAnswer = EvidenceReadiness.Ready;
        fixture.PumpUntilIdle();
        Assert.That(fixture.Executor.Requests, Has.Count.EqualTo(1));

        var faulting = new ScriptedCoordinator { PermitAnswer = EvidenceReadiness.Fault };
        var faulted = new KernelFixture(coordinator: faulting);
        faulted.Submit("r1");
        faulted.PumpUntilIdle();
        Assert.That(faulted.Executor.Requests, Is.Empty);
        Assert.That(
            faulted.Query("r1"),
            Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Faulted))
        );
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
