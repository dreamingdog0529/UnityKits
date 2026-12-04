using System;
using System.Collections.Immutable;
using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Tests;

public sealed class RecordObservationServicesTests
{
    private static readonly string[] _opened = new[] { "Opened" };

    private const string RecordView = "record-standard";

    private static KernelFixture BuildWithRecordView(IDeterministicStateCodec? codec, long stateStoreMaxTotalBytes = 64L * 1024 * 1024, int stateStoreMaxBlobBytes = 1024 * 1024, ISessionRecorder? recorder = null)
    {
        var fixture = new KernelFixture(codec: codec, stateStoreMaxTotalBytes: stateStoreMaxTotalBytes, stateStoreMaxBlobBytes: stateStoreMaxBlobBytes, recorder: recorder, start: false);
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(RecordView, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Kernel.Start(fixture.Executor);
        return fixture;
    }

    [Test]
    public void WithoutTheCodecTheSeamDegradesHonestly()
    {
        var fixture = BuildWithRecordView(codec: null);
        var services = fixture.Kernel.Recording;

        Assert.That(services.CanAddress, Is.False);
        AssertEx.Throws<KernelFaultException>(() => services.TryCaptureView(RecordView, ContractGrammar.DefaultVersion, "root", null, out _, out _));
    }

    [Test]
    public void MaterializationIsAddressedAndHonorsTheExpectedBasis()
    {
        var fixture = BuildWithRecordView(new TestDeterministicStateCodec());
        var services = fixture.Kernel.Recording;
        Assert.That(services.CanAddress, Is.True);

        Assert.That(services.TryCaptureView(RecordView, ContractGrammar.DefaultVersion, "root", null, out var first, out var mismatch), Is.True);
        Assert.That(mismatch, Is.False);
        Assert.That(first!.Snapshot.IsAddressed, Is.True);
        Assert.That(first.Canonical.Length, Is.GreaterThan(0));

        fixture.PublishInventory(1);
        fixture.AdvanceUntilIdle();
        Assert.That(services.TryCaptureView(RecordView, ContractGrammar.DefaultVersion, "root", first.Snapshot.Basis.Revision, out var stale, out var staleMismatch), Is.False);
        Assert.That(staleMismatch, Is.True);
        Assert.That(stale, Is.Null);

        Assert.That(services.TryCaptureView(RecordView, ContractGrammar.DefaultVersion, "root", null, out var fresh, out _), Is.True);
        Assert.That(services.TryCaptureView(RecordView, ContractGrammar.DefaultVersion, "root", fresh!.Snapshot.Basis.Revision, out var pinned, out _), Is.True);
        Assert.That(pinned!.Snapshot.Basis.Revision, Is.EqualTo(fresh.Snapshot.Basis.Revision));
    }

    private sealed class ThrowingCodec : IDeterministicStateCodec
    {
        public CanonicalStateResult Encode(ObservationSnapshot snapshot) => throw new InvalidOperationException("codec exploded");
    }

    [Test]
    public void ThrowingCodecDegradesAddressingOnlyNeverTheRead()
    {
        const string agentView = "agent-standard";
        var fixture = new KernelFixture(codec: new ThrowingCodec(), start: false);
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(agentView, ViewFamily.Agent, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Kernel.Start(fixture.Executor);

        var observer = new RecordingSnapshotObserver();
        fixture.Kernel.RequestSnapshot(agentView, KernelFixture._agent, "root", observer);
        fixture.AdvanceUntilIdle();

        Assert.That(observer.Refused, Is.Empty, "the read itself still succeeds when the codec throws");
        Assert.That(observer.Pinned, Has.Count.EqualTo(1));
        var pinned = observer.Pinned[0].Snapshot;
        Assert.That(pinned.Snapshot.Nodes.Length, Is.GreaterThan(0), "the materialized content is really there");
        Assert.That(pinned.Snapshot.IsAddressed, Is.False, "only the addressing degrades — the snapshot honestly carries no ContentDigest");
    }

    [Test]
    public void PredicateReferencingMaterialOutsideTheRecordViewIsRefusedWithADedicatedError()
    {
        var agentOnlyLabelExists = new RecordedPredicateDescriptor("agentOnlyLabelExists");
        var coordinator = new RecordingStateMachineTests.ScriptedRecordingCoordinator();
        var fixture = new KernelFixture(recorder: coordinator, codec: new TestDeterministicStateCodec(), start: false);
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(RecordView, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        var agentOnlyDefinition = new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ExistsExpression(new FieldPath("nodes/agentonly/attributes/label"))) }));
        fixture.Kernel.Registry.RegisterNode(new NodeRegistration("agentonly", NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("AgentOnly"), Sensitivity.Standard) }), ImmutableArray<CapabilityDeclaration>.Empty, new ExposurePolicy(ImmutableArray.CreateRange(new[] { KernelFixture.AgentDomain }))));
        fixture.Kernel.Start(fixture.Executor);

        var observer = new RecordingLifecycleObserver();
        fixture.Kernel.Recording.Start(new RecordingOpenRequest("strict", RecordView, "root", "default-redaction", ImmutableArray.CreateRange(new[] { agentOnlyLabelExists })), observer);
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_opened));

        var refused = new RecordingAssertionObserver();
        fixture.Kernel.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(agentOnlyLabelExists, agentOnlyDefinition) }), KernelFixture._agent, refused));
        fixture.AdvanceUntilIdle();
        Assert.That(refused.Results!.Value[0].Outcome, Is.EqualTo(PredicateEvaluationOutcome.Unevaluable(new OutcomeReason("RecordExposure"))), "material outside the record view's exposure is refused with the dedicated error, so the record opt-in is never bypassed through assertion evidence");
        Assert.That(coordinator.Assertions, Is.Empty, "the refused batch produces no E8");

        var diagnostic = new RecordingAssertionObserver();
        fixture.Kernel.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(agentOnlyLabelExists, agentOnlyDefinition) }), KernelFixture._agent, diagnostic, diagnosticOnly: true));
        fixture.AdvanceUntilIdle();
        Assert.That(diagnostic.Results!.Value[0].Outcome, Is.EqualTo(PredicateEvaluationOutcome.Satisfied), "the same predicate evaluates live for the agent — only the recorded path is refused");
    }

    private sealed class RecordingLifecycleObserver : IRecordingObserver
    {
        internal System.Collections.Generic.List<string> Answers { get; } = new();

        public void OnOpened(OperationId recording) => Answers.Add("Opened");

        public void OnOpenRefused(OperationId recording, string reasonCode) => Answers.Add("OpenRefused:" + reasonCode);

        public void OnClosed(OperationId recording, RecordingCloseReason reason) => Answers.Add("Closed");

        public void OnFailed(OperationId recording, string reasonCode) => Answers.Add("Failed:" + reasonCode);
    }

    [Test]
    public void AnUnregisteredOrAgentViewFailsFast()
    {
        var fixture = BuildWithRecordView(new TestDeterministicStateCodec());
        AssertEx.Throws<KernelFaultException>(() => fixture.Kernel.Recording.TryCaptureView("nope", ContractGrammar.DefaultVersion, "root", null, out _, out _));
    }

    [Test]
    public void PinnedSnapshotsAreAddressedWhenTheCodecIsPresent()
    {
        const string agentView = "agent-standard";
        var fixture = new KernelFixture(codec: new TestDeterministicStateCodec(), start: false);
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(agentView, ViewFamily.Agent, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Kernel.Start(fixture.Executor);

        var observer = new RecordingSnapshotObserver();
        var operation = fixture.Kernel.RequestSnapshot(agentView, KernelFixture._agent, "root", observer);
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Pinned.Single().Snapshot.Snapshot.IsAddressed, Is.True);

        fixture.Kernel.ReleaseSnapshot(operation);
        fixture.AdvanceUntilIdle();
    }

    [Test]
    public void LeasesAreStructuredAndIdempotent()
    {
        var fixture = BuildWithRecordView(new TestDeterministicStateCodec());
        var services = fixture.Kernel.Recording;
        services.TryCaptureView(RecordView, ContractGrammar.DefaultVersion, "root", null, out var materialization, out _);
        var recording = new OperationId("recording-1");

        Assert.That(services.TryLease(materialization!, recording), Is.EqualTo(LeaseAnswer.Retained));
        Assert.That(services.TryLease(materialization!, recording), Is.EqualTo(LeaseAnswer.Retained), "Put is idempotent by content");
        services.ReleaseRecording(recording);
    }

    [Test]
    public void ReleasingARecordingFreesOnlyItsOwnLeases()
    {
        var fixture = BuildWithRecordView(new TestDeterministicStateCodec(), stateStoreMaxTotalBytes: 700);
        fixture.Kernel.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of(new string('x', 400)), Sensitivity.Standard) }), observer: null);
        fixture.AdvanceUntilIdle();

        var services = fixture.Kernel.Recording;
        services.TryCaptureView(RecordView, ContractGrammar.DefaultVersion, "root", null, out var first, out _);
        var older = new OperationId("recording-older");
        Assert.That(services.TryLease(first!, older), Is.EqualTo(LeaseAnswer.Retained));

        fixture.PublishInventory(1);
        fixture.AdvanceUntilIdle();
        services.TryCaptureView(RecordView, ContractGrammar.DefaultVersion, "root", null, out var second, out _);
        var newer = new OperationId("recording-newer");
        Assert.That(services.TryLease(second!, newer), Is.EqualTo(LeaseAnswer.OverBudget), "another recording's evidence pin is never sacrificed for a new lease");

        services.ReleaseRecording(older);
        Assert.That(services.TryLease(second!, newer), Is.EqualTo(LeaseAnswer.Retained), "the released recording's blob is evictable, so the new lease fits");

        services.ReleaseRecording(older);
    }

    [Test]
    public void AnOverBoundBlobIsRefusedStructurally()
    {
        var fixture = BuildWithRecordView(new TestDeterministicStateCodec(), stateStoreMaxBlobBytes: 8);
        var services = fixture.Kernel.Recording;
        services.TryCaptureView(RecordView, ContractGrammar.DefaultVersion, "root", null, out var materialization, out _);

        Assert.That(services.TryLease(materialization!, new OperationId("recording-1")), Is.EqualTo(LeaseAnswer.OverBlobBound));
    }

    [Test]
    public void DiagnosticRetentionNeverFailsAnEvidenceLease()
    {
        var fixture = BuildWithRecordView(new TestDeterministicStateCodec(), stateStoreMaxTotalBytes: 700);
        fixture.Kernel.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of(new string('x', 400)), Sensitivity.Standard) }), observer: null);
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Kernel.Diagnostics.Timeline.Entries(), Is.Not.Empty, "the checkpoint holds the store's budget");

        fixture.PublishInventory(1);
        fixture.AdvanceUntilIdle();
        var services = fixture.Kernel.Recording;
        services.TryCaptureView(RecordView, ContractGrammar.DefaultVersion, "root", null, out var materialization, out _);

        Assert.That(services.TryLease(materialization!, new OperationId("recording-1")), Is.EqualTo(LeaseAnswer.Retained), "timeline pins release oldest-first before an evidence lease is refused");
        Assert.That(fixture.Kernel.Diagnostics.Timeline.Entries(), Is.Empty, "the diagnostic entries were sacrificed for the evidence blob");
    }

    [Test]
    public void TheAfterBasisIsExactAndHeldUntilTheTerminalEvidenceCommits()
    {
        var coordinator = new ScriptedCoordinator { TerminalAnswer = EvidenceReadiness.Pending };
        var fixture = BuildWithRecordView(new TestDeterministicStateCodec(), recorder: coordinator);
        fixture.Executor.OnExecute = _ => fixture.Kernel.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard) }), observer: null);
        fixture.Submit("r1");
        fixture.AdvanceUntilIdle();
        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture.AppliedProfile, CompletionEvidenceKind.Applied)));
        fixture.Advance();

        var services = fixture.Kernel.Recording;
        Assert.That(services.TryGetAfterObservation(new OperationId("r1"), out var after), Is.True, "the terminal evidence is Pending, so the exact after-basis stays held");
        var label = after!.Snapshot.Nodes.Single(node => node.Key == "save").Attributes.Single(attribute => attribute.Name == "label");
        Assert.That(label.Value, Is.EqualTo(FieldValue.Of("Saved")));

        fixture.PublishInventory(9);
        fixture.Advance();
        services.TryGetAfterObservation(new OperationId("r1"), out var unchanged);
        Assert.That(unchanged!.Snapshot.Basis.Revision, Is.EqualTo(after.Snapshot.Basis.Revision));

        coordinator.TerminalAnswer = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();
        Assert.That(coordinator.Terminals.Single().AfterWatermark, Is.EqualTo(after.Snapshot.Basis.Revision), "the retained basis is exactly the E4 after-watermark");
        Assert.That(services.TryGetAfterObservation(new OperationId("r1"), out _), Is.False, "the commit releases the retained basis");
    }

    [Test]
    public void ZeroEffectTerminalsCarryAnAfterBasisToo()
    {
        var failingPrecondition = new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("nodes/save/attributes/label"), ComparisonOperator.Eq, PredicateOperand.Of("NeverThisValue"))) }));
        var coordinator = new ScriptedCoordinator { TerminalAnswer = EvidenceReadiness.Pending };
        var fixture = new KernelFixture(codec: new TestDeterministicStateCodec(), invokePrecondition: failingPrecondition, recorder: coordinator, start: false);
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(RecordView, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Kernel.Start(fixture.Executor);

        fixture.Submit("r1");
        fixture.Advance();

        Assert.That(fixture.Kernel.Recording.TryGetAfterObservation(new OperationId("r1"), out var after), Is.True);
        Assert.That(after!.Snapshot.IsAddressed, Is.True);
        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Rejected(OutcomeReason.PreconditionFailed)));
    }
}
