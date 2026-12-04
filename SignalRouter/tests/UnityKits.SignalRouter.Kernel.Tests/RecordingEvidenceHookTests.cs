using System.Collections.Generic;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Tests;

public sealed class RecordingEvidenceHookTests
{
    private static readonly string[] _expected4 = new[] { "E5", "E6a" };
    private static readonly string[] _expected3 = new[] { "E6a", "E6b" };
    private static readonly string[] _expected2 = new[] { "Opened", "Closed" };
    private static readonly string[] _expected = new[] { "Opened" };
    private static readonly RecordedPredicateDescriptor _countAtLeastOne = new("countAtLeastOne");

    private static readonly RecordedPredicateDescriptor _agentOnlyLabelExists = new("agentOnlyLabelExists");

    private static PredicateDefinition CountAtLeastOneDefinition() => new(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("sources/inventory/count"), ComparisonOperator.Ge, PredicateOperand.Of(1L))) }));

    private static PredicateDefinition AgentOnlyLabelExistsDefinition() => new(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ExistsExpression(new FieldPath("nodes/agentonly/attributes/label"))) }));

    private static PredicateDefinition LabelExistsDefinition() => new(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("nodes/save/attributes/label"), ComparisonOperator.Eq, PredicateOperand.Of("Saved"))) }));

    private sealed class RecordingLifecycleObserver : IRecordingObserver
    {
        internal List<string> Answers { get; } = new();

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

    private static (KernelFixture Fixture, RecordingStateMachineTests.ScriptedRecordingCoordinator Coordinator) Build()
    {
        var coordinator = new RecordingStateMachineTests.ScriptedRecordingCoordinator();
        var fixture = new KernelFixture(recorder: coordinator, codec: new TestDeterministicStateCodec(), start: false);
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor("record-standard", ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Kernel.Registry.RegisterNode(new NodeRegistration("agentonly", NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("AgentOnly"), Sensitivity.Standard) }), ImmutableArray<CapabilityDeclaration>.Empty, new ExposurePolicy(ImmutableArray.CreateRange(new[] { KernelFixture.AgentDomain }))));
        fixture.Kernel.Start(fixture.Executor);
        return (fixture, coordinator);
    }

    private static RecordingOpenRequest Request() => new("strict", "record-standard", "root", "default-redaction", ImmutableArray.CreateRange(new[] { _countAtLeastOne, _agentOnlyLabelExists }));

    private static RecordingLifecycleObserver Open(KernelFixture fixture)
    {
        var observer = new RecordingLifecycleObserver();
        fixture.Kernel.Recording.Start(Request(), observer);
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected));
        return observer;
    }

    [Test]
    public void ExternalMutationsCoalesceIntoOneBarrierPerAdvanceRun()
    {
        var (fixture, coordinator) = Build();
        Open(fixture);

        fixture.Kernel.ReportObservedExternal(new ObservedExternalReport("first-effect", null, null));
        fixture.Kernel.ReportObservedExternal(new ObservedExternalReport("second-effect", null, null));
        fixture.AdvanceUntilIdle();

        Assert.That(coordinator.Barriers, Has.Count.EqualTo(1), "coalesced (ADR 0015)");
        Assert.That(coordinator.Barriers[0].SourceHint, Is.EqualTo("first-effect"));
        Assert.That(coordinator.Barriers[0].ContaminatedOperations.Length, Is.EqualTo(0));
    }

    [Test]
    public void AnExternallyCausedPublicationRaisesTheBarrierAndARequestCausedOneDoesNot()
    {
        var (fixture, coordinator) = Build();
        Open(fixture);

        fixture.PublishInventory(1);
        fixture.AdvanceUntilIdle();
        Assert.That(coordinator.Barriers, Has.Count.EqualTo(1));

        fixture.PublishInventory(2, EventCausation.OfOperation(new OperationId("r-cause")));
        fixture.AdvanceUntilIdle();
        Assert.That(coordinator.Barriers, Has.Count.EqualTo(1));
    }

    [Test]
    public void PreOpenExternalMutationsRaiseNoBarrier()
    {
        var (fixture, coordinator) = Build();
        fixture.Kernel.ReportObservedExternal(new ObservedExternalReport("before-open", null, null));
        fixture.AdvanceUntilIdle();

        var observer = new RecordingLifecycleObserver();
        var recording = fixture.Kernel.Recording.Start(Request(), observer);
        fixture.AdvanceUntilIdle();
        fixture.Kernel.Recording.Stop(recording, observer);
        fixture.AdvanceUntilIdle();

        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(coordinator.Barriers, Is.Empty);
    }

    [Test]
    public void TheTerminateDispositionDrivesTheCloseFence()
    {
        var (fixture, coordinator) = Build();
        coordinator.BarrierCloseRequest = OutcomeReason.ExternalMutation;
        var observer = Open(fixture);

        fixture.Kernel.ReportObservedExternal(new ObservedExternalReport("external-effect", null, null));
        fixture.AdvanceUntilIdle();

        Assert.That(coordinator.Barriers, Has.Count.EqualTo(1), "the barrier is recorded first");
        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.False);
        Assert.That(observer.ClosedReason.Value.Reason.Value, Is.EqualTo("ExternalMutation"));
    }

    [Test]
    public void AMidEffectExternalMutationMarksTheContaminatedRequest()
    {
        var (fixture, coordinator) = Build();
        Open(fixture);

        fixture.Submit("r-1");
        fixture.AdvanceUntilIdle();
        fixture.Kernel.ReportObservedExternal(new ObservedExternalReport("external-effect", null, null));
        fixture.AdvanceUntilIdle();

        Assert.That(coordinator.Barriers, Has.Count.EqualTo(1));
        Assert.That(coordinator.Barriers[0].ContaminatedOperations[0], Is.EqualTo(new OperationId("r-1")), "the mid-effect interaction's window overlaps the interval (guarantees.md §5.5)");

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture.AppliedProfile, CompletionEvidenceKind.Applied)));
        fixture.AdvanceUntilIdle();
    }

    [Test]
    public void APendingBarrierRetriesAndCommitsOnce()
    {
        var (fixture, coordinator) = Build();
        coordinator.BarrierReadiness = EvidenceReadiness.Pending;
        Open(fixture);

        fixture.Kernel.ReportObservedExternal(new ObservedExternalReport("external-effect", null, null));
        fixture.Advance();
        fixture.Advance();
        Assert.That(coordinator.Barriers, Is.Empty, "still in flight");

        coordinator.BarrierReadiness = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();
        Assert.That(coordinator.Barriers, Has.Count.EqualTo(1));
    }

    [Test]
    public void AWaitArmedAndResolvedWhileRecordingCommitsPairedCuts()
    {
        var (fixture, coordinator) = Build();
        Open(fixture);

        var waitObserver = new RecordingWaitObserver();
        var operation = fixture.Kernel.ArmWait(KernelFixture._labelExists.Id, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        fixture.AdvanceUntilIdle();

        Assert.That(coordinator.ArmedWaits, Has.Count.EqualTo(1));
        var armed = coordinator.ArmedWaits[0];
        Assert.That(armed.Operation, Is.EqualTo(operation));
        var expectedOperands = PredicateCanonicalizer.DigestOf(LabelExistsDefinition());
        Assert.That(armed.OperandsDigest, Is.EqualTo(expectedOperands), "the digest pins the registered definition (ADR 0015)");
        Assert.That(armed.SemanticDigest, Is.EqualTo(PredicateCanonicalizer.SemanticDigestOf(KernelFixture._labelExists, expectedOperands)));
        Assert.That(armed.Causality.Kind, Is.EqualTo(CausalityKind.Root));
        Assert.That(armed.ArmedViewSequence, Is.EqualTo(0L));

        fixture.Kernel.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard) }), observer: null);
        fixture.AdvanceUntilIdle();

        Assert.That(waitObserver.Resolutions[0].Resolution, Is.EqualTo(PredicateResolution.Satisfied));
        Assert.That(coordinator.ResolvedWaits, Has.Count.EqualTo(1));
        var resolved = coordinator.ResolvedWaits[0];
        Assert.That(resolved.Operation, Is.EqualTo(operation));
        Assert.That(resolved.Outcome, Is.EqualTo(PredicateResolution.Satisfied));
        Assert.That(resolved.WitnessOrFinal.Snapshot.IsAddressed, Is.True, "the witness is the addressed record-view materialization (guarantees.md §5.6)");
        Assert.That(resolved.ResolvedViewSequence, Is.EqualTo(1L));
    }

    [Test]
    public void WaitOperandValuesAreNotRecordedOnlyTheirDigest()
    {
        var (fixture, coordinator) = Build();
        Open(fixture);

        var waitObserver = new RecordingWaitObserver();
        fixture.Kernel.ArmWait(KernelFixture._labelExists.Id, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        fixture.AdvanceUntilIdle();

        Assert.That(coordinator.ArmedWaits, Has.Count.EqualTo(1));
        var armed = coordinator.ArmedWaits[0];
        Assert.That(armed.OperandsDigest, Is.EqualTo(PredicateCanonicalizer.DigestOf(LabelExistsDefinition())), "the E6a carries the digest of the registered definition — the operand values themselves are not recorded");
        Assert.That(armed.OperandsDigest, Is.Not.EqualTo(PredicateCanonicalizer.DigestOf(CountAtLeastOneDefinition())), "the digest identifies these operands, not another wait's");
        Assert.That(armed.SemanticDigest, Is.EqualTo(PredicateCanonicalizer.SemanticDigestOf(KernelFixture._labelExists, armed.OperandsDigest)), "E1 pins the definition the digest names");
    }

    private sealed class PermitCapturingCoordinator : ISessionRecorder
    {
        internal EvidenceReadiness PermitAnswer { get; set; } = EvidenceReadiness.Ready;

        internal List<DispatchEvidence> Permits { get; } = new();

        public EvidenceReadiness PrepareAdmission(AdmissionEvidence evidence) => EvidenceReadiness.Ready;

        public EvidenceReadiness PrepareDispatch(DispatchEvidence evidence)
        {
            Permits.Add(evidence);
            return PermitAnswer;
        }

        public EvidenceReadiness CommitTerminal(TerminalEvidence evidence) => EvidenceReadiness.Ready;
    }

    [Test]
    public void E3RematerializesAtTheNewRevisionWhenTheBasisMoves()
    {
        var coordinator = new PermitCapturingCoordinator { PermitAnswer = EvidenceReadiness.Pending };
        var fixture = new KernelFixture(recorder: coordinator, codec: new TestDeterministicStateCodec(), start: false);
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor("record-standard", ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Kernel.Start(fixture.Executor);

        fixture.Submit("r-1");
        fixture.Advance();
        fixture.Advance();
        Assert.That(coordinator.Permits, Has.Count.GreaterThanOrEqualTo(1));
        var firstRevision = coordinator.Permits[0].Watermark;
        Assert.That(fixture.Executor.Requests, Is.Empty, "the permit evidence is held at the first revision");

        fixture.Kernel.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard) }), observer: null);
        fixture.Advance();
        fixture.Advance();
        Assert.That(fixture.Executor.Requests, Is.Empty);
        Assert.That(coordinator.Permits[^1].Watermark, Is.GreaterThan(firstRevision), "once the basis has moved, the next E3 attempt already speaks for the new revision — it never materializes silently at the stale one");

        coordinator.PermitAnswer = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();

        var last = coordinator.Permits[^1];
        Assert.That(fixture.Kernel.Recording.TryCaptureView("record-standard", ContractGrammar.DefaultVersion, "root", null, out var current, out _), Is.True);
        Assert.That(last.Watermark, Is.EqualTo(current!.Snapshot.Basis.Revision), "the E3 revision is exactly the current basis — never silently a different one");
        Assert.That(fixture.Executor.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void AnImmediatelySatisfiedWaitCommitsBothCuts()
    {
        var (fixture, coordinator) = Build();
        Open(fixture);

        fixture.Kernel.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard) }), observer: null);
        fixture.AdvanceUntilIdle();

        var waitObserver = new RecordingWaitObserver();
        fixture.Kernel.ArmWait(KernelFixture._labelExists.Id, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        fixture.AdvanceUntilIdle();

        Assert.That(waitObserver.Resolutions[0].Resolution, Is.EqualTo(PredicateResolution.Satisfied));
        Assert.That(coordinator.ArmedWaits, Has.Count.EqualTo(1));
        Assert.That(coordinator.ResolvedWaits, Has.Count.EqualTo(1));
        Assert.That(coordinator.ArmedWaits[0].ArmedViewSequence, Is.EqualTo(0L));
        Assert.That(coordinator.ResolvedWaits[0].ResolvedViewSequence, Is.EqualTo(1L));
    }

    [Test]
    public void APreOpenWaitResolvingDuringRecordingProducesNoCuts()
    {
        var (fixture, coordinator) = Build();
        var waitObserver = new RecordingWaitObserver();
        fixture.Kernel.ArmWait(KernelFixture._labelExists.Id, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        fixture.AdvanceUntilIdle();

        Open(fixture);
        fixture.Kernel.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard) }), observer: null);
        fixture.AdvanceUntilIdle();

        Assert.That(waitObserver.Resolutions[0].Resolution, Is.EqualTo(PredicateResolution.Satisfied));
        Assert.That(coordinator.ArmedWaits, Is.Empty, "the arm predates E1");
        Assert.That(coordinator.ResolvedWaits, Is.Empty, "an unrecorded arm must not produce an unpaired resolution cut");
    }

    [Test]
    public void TheCloseFenceCancelsRecordedWaitsWithResolutionCuts()
    {
        var (fixture, coordinator) = Build();
        var observer = new RecordingLifecycleObserver();
        var recording = fixture.Kernel.Recording.Start(Request(), observer);
        fixture.AdvanceUntilIdle();

        var waitObserver = new RecordingWaitObserver();
        fixture.Kernel.ArmWait(KernelFixture._labelExists.Id, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        fixture.AdvanceUntilIdle();

        fixture.Kernel.Recording.Stop(recording, observer);
        fixture.AdvanceUntilIdle();

        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(waitObserver.Resolutions[0].Resolution, Is.EqualTo(PredicateResolution.Cancelled));
        Assert.That(coordinator.ResolvedWaits, Has.Count.EqualTo(1));
        Assert.That(coordinator.ResolvedWaits[0].Outcome, Is.EqualTo(PredicateResolution.Cancelled), "the close fence resolves armed waits with their E6b before E7 (guarantees.md §5.9)");
    }

    [Test]
    public void AWaitArmedDuringTheCloseFenceCarriesNoEvidence()
    {
        var (fixture, coordinator) = Build();
        var observer = new RecordingLifecycleObserver();
        var recording = fixture.Kernel.Recording.Start(Request(), observer);
        fixture.AdvanceUntilIdle();

        fixture.Submit("r-1");
        fixture.AdvanceUntilIdle();
        fixture.Kernel.Recording.Stop(recording, observer);
        var waitObserver = new RecordingWaitObserver();
        fixture.Kernel.ArmWait(KernelFixture._labelExists.Id, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        fixture.Advance();

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture.AppliedProfile, CompletionEvidenceKind.Applied)));
        fixture.AdvanceUntilIdle();

        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(waitObserver.Resolutions[0].Resolution, Is.EqualTo(PredicateResolution.Cancelled));
        Assert.That(coordinator.ArmedWaits, Is.Empty, "E6a bears only while Active (ADR 0015)");
        Assert.That(coordinator.ResolvedWaits, Is.Empty);
    }

    [Test]
    public void ARecordedAssertionCommitsE8AgainstTheRecordProjection()
    {
        var (fixture, coordinator) = Build();
        fixture.PublishInventory(5);
        fixture.AdvanceUntilIdle();
        Open(fixture);

        var assertionObserver = new RecordingAssertionObserver();
        fixture.Kernel.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(_countAtLeastOne, CountAtLeastOneDefinition()) }), KernelFixture._agent, assertionObserver));
        fixture.AdvanceUntilIdle();

        Assert.That(assertionObserver.Results!.Value[0].Outcome, Is.EqualTo(PredicateEvaluationOutcome.Satisfied));
        Assert.That(coordinator.Assertions, Has.Count.EqualTo(1));
        var evidence = coordinator.Assertions[0];
        Assert.That(evidence.Predicate, Is.EqualTo(_countAtLeastOne));
        Assert.That(evidence.OperandsDigest, Is.EqualTo(PredicateCanonicalizer.DigestOf(CountAtLeastOneDefinition())));
        Assert.That(evidence.Domain, Is.EqualTo(KernelFixture.RecordDomain));
        Assert.That(evidence.Outcome, Is.EqualTo(PredicateEvaluationOutcome.Satisfied));
        Assert.That(evidence.Snapshot.Snapshot.IsAddressed, Is.True, "E8 persists the addressed record-domain projection (verification.md §3.3)");
        Assert.That(evidence.Clauses.Length, Is.EqualTo(1));
    }

    [Test]
    public void MissingE8ForAnAlreadyDeliveredAnswerDegradesTheArtifact()
    {
        var (fixture, coordinator) = Build();
        fixture.PublishInventory(5);
        fixture.AdvanceUntilIdle();
        var observer = Open(fixture);

        coordinator.AssertionAnswer = EvidenceReadiness.Fault;
        var assertionObserver = new RecordingAssertionObserver();
        fixture.Kernel.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(_countAtLeastOne, CountAtLeastOneDefinition()) }), KernelFixture._agent, assertionObserver));
        fixture.AdvanceUntilIdle();

        Assert.That(assertionObserver.Results!.Value[0].Outcome, Is.EqualTo(PredicateEvaluationOutcome.Satisfied), "the answer reached the caller");
        Assert.That(coordinator.Assertions, Is.Empty, "the E8 was never committed");
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.False);
        Assert.That(observer.ClosedReason.Value.Reason.Value, Is.EqualTo("SinkFault"));
    }

    [Test]
    public void MissingE8OnAQueuedRetryFaultDegradesTheArtifact()
    {
        var (fixture, coordinator) = Build();
        fixture.PublishInventory(5);
        fixture.AdvanceUntilIdle();
        var observer = Open(fixture);

        coordinator.AssertionAnswer = EvidenceReadiness.Pending;
        var assertionObserver = new RecordingAssertionObserver();
        fixture.Kernel.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(_countAtLeastOne, CountAtLeastOneDefinition()) }), KernelFixture._agent, assertionObserver));
        fixture.Advance();

        Assert.That(assertionObserver.Results!.Value[0].Outcome, Is.EqualTo(PredicateEvaluationOutcome.Satisfied), "the answer reached the caller");
        Assert.That(coordinator.Assertions, Is.Empty, "the E8 is still queued behind its pending answer");

        coordinator.AssertionAnswer = EvidenceReadiness.Fault;
        fixture.AdvanceUntilIdle();

        Assert.That(coordinator.Assertions, Is.Empty, "the E8 was never committed");
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.False);
        Assert.That(observer.ClosedReason.Value.Reason.Value, Is.EqualTo("SinkFault"));
    }

    [Test]
    public void ADiagnosticOnlyBatchProducesNoEvidence()
    {
        var (fixture, coordinator) = Build();
        fixture.PublishInventory(5);
        fixture.AdvanceUntilIdle();
        Open(fixture);

        var assertionObserver = new RecordingAssertionObserver();
        fixture.Kernel.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(_countAtLeastOne, CountAtLeastOneDefinition()) }), KernelFixture._agent, assertionObserver, diagnosticOnly: true));
        fixture.AdvanceUntilIdle();

        Assert.That(assertionObserver.Results!.Value[0].Outcome, Is.EqualTo(PredicateEvaluationOutcome.Satisfied));
        Assert.That(coordinator.Assertions, Is.Empty, "diagnostic answers the live caller only");
    }

    [Test]
    public void ARecordHiddenPredicateIsRefusedWithADistinctError()
    {
        var (fixture, coordinator) = Build();
        Open(fixture);

        var refused = new RecordingAssertionObserver();
        fixture.Kernel.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(_agentOnlyLabelExists, AgentOnlyLabelExistsDefinition()) }), KernelFixture._agent, refused));
        fixture.AdvanceUntilIdle();
        Assert.That(refused.Results!.Value[0].Outcome, Is.EqualTo(PredicateEvaluationOutcome.Unevaluable(new OutcomeReason("RecordExposure"))));
        Assert.That(coordinator.Assertions, Is.Empty);

        var diagnostic = new RecordingAssertionObserver();
        fixture.Kernel.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(_agentOnlyLabelExists, AgentOnlyLabelExistsDefinition()) }), KernelFixture._agent, diagnostic, diagnosticOnly: true));
        fixture.AdvanceUntilIdle();
        Assert.That(diagnostic.Results!.Value[0].Outcome, Is.EqualTo(PredicateEvaluationOutcome.Satisfied));
    }

    [Test]
    public void AResolutionNeverOutrunsAPendingArm()
    {
        var (fixture, coordinator) = Build();
        Open(fixture);

        coordinator.WaitArmedAnswer = EvidenceReadiness.Pending;
        var waitObserver = new RecordingWaitObserver();
        fixture.Kernel.ArmWait(KernelFixture._labelExists.Id, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        fixture.Advance();

        fixture.Kernel.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard) }), observer: null);
        fixture.Advance();
        fixture.Advance();
        Assert.That(waitObserver.Resolutions[0].Resolution, Is.EqualTo(PredicateResolution.Satisfied));
        Assert.That(coordinator.ResolvedWaits, Is.Empty, "held behind the parked arm");

        coordinator.WaitArmedAnswer = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();
        Assert.That(coordinator.CommitOrder, Is.EqualTo(_expected3));
    }

    [Test]
    public void AFaultedQueuedArmSuppressesItsResolutionCut()
    {
        var (fixture, coordinator) = Build();
        Open(fixture);

        coordinator.WaitArmedAnswer = EvidenceReadiness.Pending;
        var waitObserver = new RecordingWaitObserver();
        fixture.Kernel.ArmWait(KernelFixture._labelExists.Id, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        fixture.Advance();

        coordinator.WaitArmedAnswer = EvidenceReadiness.Fault;
        fixture.Advance();
        fixture.Advance();

        fixture.Kernel.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard) }), observer: null);
        fixture.AdvanceUntilIdle();

        Assert.That(waitObserver.Resolutions[0].Resolution, Is.EqualTo(PredicateResolution.Satisfied));
        Assert.That(coordinator.ArmedWaits, Is.Empty);
        Assert.That(coordinator.ResolvedWaits, Is.Empty, "an arm that never reached the artifact must not leave an unpaired E6b (R1)");
    }

    [Test]
    public void EvidenceProducedBehindAPendingBarrierStaysBehindIt()
    {
        var (fixture, coordinator) = Build();
        Open(fixture);

        coordinator.BarrierReadiness = EvidenceReadiness.Pending;
        fixture.Kernel.ReportObservedExternal(new ObservedExternalReport("external-effect", null, null));
        fixture.Advance();

        var waitObserver = new RecordingWaitObserver();
        fixture.Kernel.ArmWait(KernelFixture._labelExists.Id, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        fixture.Advance();
        fixture.Advance();
        Assert.That(coordinator.ArmedWaits, Is.Empty, "held behind the pending barrier");

        coordinator.BarrierReadiness = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();
        Assert.That(coordinator.CommitOrder, Is.EqualTo(_expected4));
    }

    [Test]
    public void AnAdmissionWaitsBehindAPendingBarrier()
    {
        var (fixture, coordinator) = Build();
        Open(fixture);

        coordinator.BarrierReadiness = EvidenceReadiness.Pending;
        fixture.Kernel.ReportObservedExternal(new ObservedExternalReport("external-effect", null, null));
        fixture.Advance();

        fixture.Submit("r-1");
        fixture.Advance();
        fixture.Advance();
        Assert.That(coordinator.CommitOrder, Is.Empty, "held behind the pending barrier");

        coordinator.BarrierReadiness = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();
        Assert.That(coordinator.CommitOrder.Count, Is.GreaterThanOrEqualTo(2));
        Assert.That(coordinator.CommitOrder[0], Is.EqualTo("E5"));
        Assert.That(coordinator.CommitOrder[1], Is.EqualTo("E2"));

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture.AppliedProfile, CompletionEvidenceKind.Applied)));
        fixture.AdvanceUntilIdle();
    }

    [Test]
    public void ASatisfiedWaitTheRecordViewCannotReproduceDegradesTheRecording()
    {
        var (fixture, coordinator) = Build();
        var observer = new RecordingLifecycleObserver();
        fixture.Kernel.Recording.Start(Request(), observer);
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected));

        var waitObserver = new RecordingWaitObserver();
        fixture.Kernel.ArmWait(_agentOnlyLabelExists.Id, AgentOnlyLabelExistsDefinition(), KernelFixture._agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        fixture.AdvanceUntilIdle();

        Assert.That(waitObserver.Resolutions[0].Resolution, Is.EqualTo(PredicateResolution.Satisfied));
        Assert.That(coordinator.ArmedWaits, Has.Count.EqualTo(1));
        Assert.That(coordinator.ResolvedWaits, Has.Count.EqualTo(1), "the pair still records — R1 stays intact; honesty comes from the close reason");
        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.False);
        Assert.That(observer.ClosedReason.Value.Reason.Value, Is.EqualTo("RecordExposure"));
    }

    [Test]
    public void TheCloseFenceWaitsForItsOwnCancellationEvidence()
    {
        var (fixture, coordinator) = Build();
        var observer = new RecordingLifecycleObserver();
        var recording = fixture.Kernel.Recording.Start(Request(), observer);
        fixture.AdvanceUntilIdle();

        var waitObserver = new RecordingWaitObserver();
        fixture.Kernel.ArmWait(KernelFixture._labelExists.Id, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        fixture.AdvanceUntilIdle();

        coordinator.WaitResolvedAnswer = EvidenceReadiness.Pending;
        fixture.Kernel.Recording.Stop(recording, observer);
        fixture.Advance();
        fixture.Advance();
        Assert.That(waitObserver.Resolutions[0].Resolution, Is.EqualTo(PredicateResolution.Cancelled));
        Assert.That(observer.Answers, Is.EqualTo(_expected), "E7 must not commit over the cancellation's parked E6b (reader rule R1)");

        coordinator.WaitResolvedAnswer = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(coordinator.ResolvedWaits, Has.Count.EqualTo(1));
    }

    [Test]
    public void APendingE8ParksAndTheCloseFenceWaitsForIt()
    {
        var (fixture, coordinator) = Build();
        fixture.PublishInventory(5);
        fixture.AdvanceUntilIdle();
        var observer = new RecordingLifecycleObserver();
        var recording = fixture.Kernel.Recording.Start(Request(), observer);
        fixture.AdvanceUntilIdle();

        coordinator.AssertionAnswer = EvidenceReadiness.Pending;
        var assertionObserver = new RecordingAssertionObserver();
        fixture.Kernel.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(_countAtLeastOne, CountAtLeastOneDefinition()) }), KernelFixture._agent, assertionObserver));
        fixture.Advance();
        Assert.That(assertionObserver.Results, Is.Not.Null, "the live answer never waits on evidence durability (E8 is atomic)");

        fixture.Kernel.Recording.Stop(recording, observer);
        fixture.Advance();
        fixture.Advance();
        Assert.That(observer.Answers, Is.EqualTo(_expected), "the fence waits for the parked E8 (ADR 0015)");

        coordinator.AssertionAnswer = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(coordinator.Assertions, Has.Count.EqualTo(1));
    }
}
