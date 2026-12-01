using System;
using NUnit.Framework;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel.Tests;

public sealed class EvidenceMaterialSufficiencyTests
{
    private static readonly ContentId _afterView = new(
        "fnv1a64",
        1,
        DigestValue.From(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 })
    );

    private static TerminalCut CutOf(TerminalEvidence evidence) =>
        new(
            new EvidenceSequence(1),
            evidence.Request,
            evidence.Order,
            evidence.Outcome,
            evidence.EffectPermitted,
            _afterView,
            evidence.RejectionReason,
            evidence.FaultCode,
            evidence.Completion,
            evidence.Postcondition,
            evidence.Cancellation,
            evidence.Commitments
        );

    private static (KernelFixture Fixture, ScriptedCoordinator Coordinator) Build(
        PredicateDefinition? precondition = null
    )
    {
        var coordinator = new ScriptedCoordinator();
        var fixture = new KernelFixture(
            coordinator: coordinator,
            codec: new TestCanonicalStateCodec(),
            invokePrecondition: precondition
        );
        return (fixture, coordinator);
    }

    [Test]
    public void TheAdmissionEvidenceCarriesTheRecordedProjection()
    {
        var (fixture, coordinator) = Build();
        fixture.Submit("r-1");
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

        var admission = coordinator.Admissions[0];
        Assert.That(
            InvocationCanonicalizer.DigestOf(admission.Arguments),
            Is.EqualTo(admission.Invocation.Arguments),
            "the recorded form re-digests to the invocation's redacted digest"
        );
        _ = new AdmissionCut(
            new EvidenceSequence(0),
            admission.Request,
            admission.Order,
            admission.Fingerprint,
            admission.Invocation,
            admission.Arguments,
            admission.ResolvedTarget,
            admission.Envelope
        ); // コンストラクタの不変条件がものさしです。例外が出たらテストは失敗します
    }

    [Test]
    public void ASucceededTerminalIsE4Sufficient()
    {
        var (fixture, coordinator) = Build();
        fixture.Submit("r-1");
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

        var evidence = coordinator.Terminals[0];
        Assert.That(evidence.Outcome, Is.EqualTo(InteractionOutcome.Succeeded));
        Assert.That(evidence.Completion, Is.Not.Null, "the adapter's completion evidence is kept");
        _ = CutOf(evidence); // コンストラクタの不変条件がものさしです。例外が出たらテストは失敗します
    }

    [Test]
    public void APreconditionRejectionIsE4Sufficient()
    {
        var (fixture, coordinator) = Build(
            precondition: new PredicateDefinition(
                ValueArray<PredicateClause>.From(
                    new[]
                    {
                        new PredicateClause(
                            new ClauseId("c0"),
                            new ComparisonExpression(
                                new FieldPath("nodes/save/attributes/label"),
                                ComparisonOperator.Eq,
                                PredicateOperand.Of("Never")
                            )
                        ),
                    }
                )
            )
        );
        fixture.Submit("r-1");
        fixture.PumpUntilIdle();

        var evidence = coordinator.Terminals[0];
        Assert.That(evidence.Outcome, Is.EqualTo(InteractionOutcome.Rejected));
        Assert.That(evidence.EffectPermitted, Is.False);
        _ = CutOf(evidence); // コンストラクタの不変条件がものさしです。例外が出たらテストは失敗します
    }

    [Test]
    public void AnEvidenceUnavailableFaultIsE4Sufficient()
    {
        var (fixture, coordinator) = Build();
        coordinator.PermitAnswer = EvidenceReadiness.Fault;
        fixture.Submit("r-1");
        fixture.PumpUntilIdle();

        var evidence = coordinator.Terminals[0];
        Assert.That(evidence.Outcome, Is.EqualTo(InteractionOutcome.Faulted));
        Assert.That(evidence.FaultCode, Is.EqualTo(FaultCode.EvidenceUnavailable));
        Assert.That(evidence.EffectPermitted, Is.False);
        _ = CutOf(evidence); // コンストラクタの不変条件がものさしです。例外が出たらテストは失敗します
    }

    [Test]
    public void AQueueTimeCancellationCarriesFullEvidence()
    {
        var (fixture, coordinator) = Build();
        fixture.Submit("r-1");
        fixture.PumpUntilIdle();
        fixture.Submit("r-2");
        fixture.Pump();
        fixture.Runtime.Control.RequestCancel(new RequestId("r-2"));
        fixture.Pump();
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

        var evidence = coordinator.Terminals[1];
        Assert.That(evidence.Request, Is.EqualTo(new RequestId("r-2")));
        Assert.That(evidence.Outcome, Is.EqualTo(InteractionOutcome.Cancelled));
        Assert.That(evidence.Cancellation, Is.Not.Null);
        Assert.That(evidence.Cancellation!.Phase, Is.EqualTo(CancellationPhase.BeforeEffect));
        Assert.That(evidence.Cancellation.Disposition, Is.EqualTo("PreEffect"));
        Assert.That(
            evidence.Cancellation.ObservedOrder,
            Is.GreaterThanOrEqualTo(evidence.Cancellation.RequestedOrder)
        );
        _ = CutOf(evidence); // コンストラクタの不変条件がものさしです。例外が出たらテストは失敗します
    }

    [Test]
    public void AnAdapterCancellationDispositionRidesIntoE4()
    {
        var (fixture, coordinator) = Build();
        fixture.Submit("r-1");
        fixture.PumpUntilIdle();
        fixture.Executor.CompleteLast(
            EffectResolution.Cancelled(CancellationPhase.DuringEffect, "Cooperative")
        );
        fixture.PumpUntilIdle();

        var evidence = coordinator.Terminals[0];
        Assert.That(evidence.Cancellation!.Phase, Is.EqualTo(CancellationPhase.DuringEffect));
        Assert.That(evidence.Cancellation.Disposition, Is.EqualTo("Cooperative"));
        Assert.That(evidence.Cancellation.EffectStarted, Is.True);
        _ = CutOf(evidence); // コンストラクタの不変条件がものさしです。例外が出たらテストは失敗します
    }

    [Test]
    public void AMalformedDispositionNeverReachesTheKernel()
    {
        // SDK の境界でコードの文法はすでに守られているので、ターミナルでの CancellationEvidence の
        // 組み立てが、それを理由に例外になることはありません。
        AssertEx.Throws<ArgumentException>(() =>
            _ = EffectResolution.Cancelled(CancellationPhase.DuringEffect, "co-op!")
        );
    }

    [Test]
    public void CommitmentsMatchContinuationsAndLaterAdmissions()
    {
        var (fixture, coordinator) = Build();
        fixture.Submit("r-1");
        fixture.PumpUntilIdle();
        fixture.Executor.CompleteLast(
            EffectResolution.Succeeded(
                new CompletionEvidence(
                    KernelFixture._applied,
                    CompletionEvidenceKind.Applied,
                    default
                )
            ),
            ValueArray<ContinuationRequest>.From(
                new[]
                {
                    new ContinuationRequest(
                        KernelFixture._invoke,
                        TargetReference.ForKey(new AuthorKey("save")),
                        InvocationPayload.Empty
                    ),
                }
            )
        );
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

        var parent = coordinator.Terminals[0];
        Assert.That(parent.Commitments.Count, Is.EqualTo(1));
        Assert.That(parent.Commitments[0].Ordinal, Is.Zero);

        var child = coordinator.Admissions[1];
        Assert.That(
            child.Fingerprint,
            Is.EqualTo(parent.Commitments[0].Fingerprint),
            "the committed fingerprint is exactly the admitted child's"
        );
        _ = CutOf(parent); // コンストラクタの不変条件がものさしです。例外が出たらテストは失敗します
    }

    [Test]
    public void AnExecutorRefusalIsE4Sufficient()
    {
        var (fixture, coordinator) = Build();
        fixture.Executor.Behavior = ScriptedExecutor.Mode.Refuse;
        fixture.Submit("r-1");
        fixture.PumpUntilIdle();

        var evidence = coordinator.Terminals[0];
        Assert.That(evidence.Outcome, Is.EqualTo(InteractionOutcome.Faulted));
        Assert.That(evidence.EffectStarted, Is.False);
        _ = CutOf(evidence); // コンストラクタの不変条件がものさしです。例外が出たらテストは失敗します
    }

    [Test]
    public void APostconditionFaultIsE4Sufficient()
    {
        var coordinator = new ScriptedCoordinator();
        var fixture = new KernelFixture(
            coordinator: coordinator,
            codec: new TestCanonicalStateCodec(),
            invokePostcondition: new PredicateDefinition(
                ValueArray<PredicateClause>.From(
                    new[]
                    {
                        new PredicateClause(
                            new ClauseId("c0"),
                            new ComparisonExpression(
                                new FieldPath("nodes/save/attributes/label"),
                                ComparisonOperator.Eq,
                                PredicateOperand.Of("Never")
                            )
                        ),
                    }
                )
            )
        );
        fixture.Submit("r-1");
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

        var evidence = coordinator.Terminals[0];
        Assert.That(evidence.FaultCode, Is.EqualTo(FaultCode.CompletionPostconditionNotSatisfied));
        Assert.That(evidence.Postcondition, Is.EqualTo(PostconditionResult.False));
        _ = CutOf(evidence); // コンストラクタの不変条件がものさしです。例外が出たらテストは失敗します
    }

    [Test]
    public void AnActiveCancellationObservesALaterOrderThanItRequested()
    {
        var (fixture, coordinator) = Build();
        fixture.Submit("r-1");
        fixture.PumpUntilIdle();
        fixture.Runtime.Control.RequestCancel(new RequestId("r-1"));
        fixture.Pump();
        fixture.Submit("r-2");
        fixture.Pump();
        fixture.Executor.CompleteLast(
            EffectResolution.Cancelled(CancellationPhase.DuringEffect, "Cooperative")
        );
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

        var evidence = coordinator.Terminals[0];
        Assert.That(evidence.Request, Is.EqualTo(new RequestId("r-1")));
        Assert.That(evidence.Cancellation!.RequestedOrder, Is.EqualTo(new LogicalOrder(1)));
        Assert.That(
            evidence.Cancellation.ObservedOrder,
            Is.EqualTo(new LogicalOrder(2)),
            "r-2's admission advanced the order between request and observation"
        );
        _ = CutOf(evidence); // コンストラクタの不変条件がものさしです。例外が出たらテストは失敗します
    }

    [Test]
    public void SecretArgumentsAdmitAndRedigestAsReferences()
    {
        var coordinator = new ScriptedCoordinator();
        var fixture = new KernelFixture(
            coordinator: coordinator,
            codec: new TestCanonicalStateCodec(),
            invokeSchema: new ArgumentSchema(
                ValueArray<ArgumentField>.From(
                    new[]
                    {
                        new ArgumentField(
                            "token",
                            FieldType.String,
                            required: true,
                            Sensitivity.Sensitive
                        ),
                    }
                )
            )
        );
        fixture.Submit(
            "r-1",
            payload: new InvocationPayload(
                ValueArray<NamedField>.From(
                    new[] { new NamedField("token", FieldValue.Of("hunter2")) }
                )
            )
        );
        fixture.PumpUntilIdle();

        var admission = coordinator.Admissions[0];
        Assert.That(admission.Arguments.Fields[0].IsSecret, Is.True);
        Assert.That(
            InvocationCanonicalizer.DigestOf(admission.Arguments),
            Is.EqualTo(admission.Invocation.Arguments)
        );
    }

    [Test]
    public void StalledAdmissionsQueueAndHonorCancels()
    {
        var (fixture, coordinator) = Build();
        coordinator.AdmissionAnswer = EvidenceReadiness.Pending;
        fixture.Submit("r-1");
        fixture.Submit("r-2");
        fixture.Pump(maxTurns: 4);
        fixture.Runtime.Control.RequestCancel(new RequestId("r-1"));
        fixture.Pump(maxTurns: 4);

        coordinator.AdmissionAnswer = EvidenceReadiness.Ready;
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

        // 止まっていた受け付けは両方とも（単一スロットでの上書きなしに）順番どおり残っていて、
        // その間に届いたキャンセルは BeforeEffect として効きました。
        Assert.That(coordinator.Admissions, Has.Count.EqualTo(2));
        Assert.That(coordinator.Admissions[0].Request, Is.EqualTo(new RequestId("r-1")));
        Assert.That(coordinator.Admissions[1].Request, Is.EqualTo(new RequestId("r-2")));
        var cancelled = coordinator.Terminals[0];
        Assert.That(cancelled.Request, Is.EqualTo(new RequestId("r-1")));
        Assert.That(cancelled.Outcome, Is.EqualTo(InteractionOutcome.Cancelled));
        Assert.That(cancelled.Cancellation!.Phase, Is.EqualTo(CancellationPhase.BeforeEffect));
    }

    [Test]
    public void AnOverLimitContinuationListYieldsEmptyCommitments()
    {
        var (fixture, coordinator) = Build();
        fixture.Submit("r-1");
        fixture.PumpUntilIdle();
        var overLimit = new ContinuationRequest[33]; // MaxContinuationsPerParent の既定値は 32 です
        for (var i = 0; i < overLimit.Length; i++)
        {
            overLimit[i] = new ContinuationRequest(
                KernelFixture._invoke,
                TargetReference.ForKey(new AuthorKey("save")),
                InvocationPayload.Empty
            );
        }

        fixture.Executor.CompleteLast(
            EffectResolution.Succeeded(
                new CompletionEvidence(
                    KernelFixture._applied,
                    CompletionEvidenceKind.Applied,
                    default
                )
            ),
            ValueArray<ContinuationRequest>.From(overLimit)
        );
        fixture.PumpUntilIdle();

        var evidence = coordinator.Terminals[0];
        Assert.That(evidence.Commitments.Count, Is.Zero);
        Assert.That(evidence.Continuations.Count, Is.Zero);
        Assert.That(fixture.TraceKinds(), Has.Some.Contains("ContinuationLimitExceeded"));
        _ = CutOf(evidence); // コンストラクタの不変条件がものさしです。例外が出たらテストは失敗します
    }

    [Test]
    public void AnUnresolvableContinuationDropsTheWholeCommitmentList()
    {
        var (fixture, coordinator) = Build();
        fixture.Submit("r-1");
        fixture.PumpUntilIdle();
        fixture.Executor.CompleteLast(
            EffectResolution.Succeeded(
                new CompletionEvidence(
                    KernelFixture._applied,
                    CompletionEvidenceKind.Applied,
                    default
                )
            ),
            ValueArray<ContinuationRequest>.From(
                new[]
                {
                    new ContinuationRequest(
                        KernelFixture._invoke,
                        TargetReference.ForKey(new AuthorKey("save")),
                        InvocationPayload.Empty
                    ),
                    new ContinuationRequest(
                        KernelFixture._invoke,
                        TargetReference.ForKey(new AuthorKey("missing")),
                        InvocationPayload.Empty
                    ),
                }
            )
        );
        fixture.PumpUntilIdle();

        var evidence = coordinator.Terminals[0];
        Assert.That(evidence.Commitments.Count, Is.Zero, "never partially honored");
        Assert.That(evidence.Continuations.Count, Is.Zero, "admissions agree with commitments");
        Assert.That(fixture.TraceKinds(), Has.Some.Contains("ContinuationCommitmentFailed"));
        Assert.That(coordinator.Admissions, Has.Count.EqualTo(1), "no child was admitted");
    }
}
