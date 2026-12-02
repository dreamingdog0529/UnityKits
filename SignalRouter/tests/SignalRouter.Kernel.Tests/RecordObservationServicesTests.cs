using System.Linq;
using NUnit.Framework;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel.Tests;

public sealed class RecordObservationServicesTests
{
    private static readonly ViewContractRef _recordView = new(new ViewContractId("record-standard"), new ContractVersion(1, 0));

    private static readonly Principal _recorder = new(Principal.WellKnownKinds.TestHarness, "recorder");

    private static KernelFixture BuildWithRecordView(ICanonicalStateCodec? codec, long stateStoreMaxTotalBytes = 64L * 1024 * 1024, int stateStoreMaxBlobBytes = 1024 * 1024, IEvidenceCoordinator? coordinator = null)
    {
        var fixture = new KernelFixture(codec: codec, stateStoreMaxTotalBytes: stateStoreMaxTotalBytes, stateStoreMaxBlobBytes: stateStoreMaxBlobBytes, coordinator: coordinator, start: false);
        fixture.Runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(_recordView, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Runtime.Start(fixture.Executor);
        return fixture;
    }

    [Test]
    public void WithoutTheCodecTheSeamDegradesHonestly()
    {
        var fixture = BuildWithRecordView(codec: null);
        var services = fixture.Runtime.RecordObservation;

        Assert.That(services.CanAddress, Is.False);
        AssertEx.Throws<KernelFaultException>(() => services.TryMaterializeView(_recordView, "root", null, out _, out _));
    }

    [Test]
    public void MaterializationIsAddressedAndHonorsTheExpectedBasis()
    {
        var fixture = BuildWithRecordView(new TestCanonicalStateCodec());
        var services = fixture.Runtime.RecordObservation;
        Assert.That(services.CanAddress, Is.True);

        Assert.That(services.TryMaterializeView(_recordView, "root", null, out var first, out var mismatch), Is.True);
        Assert.That(mismatch, Is.False);
        Assert.That(first!.Snapshot.IsAddressed, Is.True);
        Assert.That(first.Canonical.Length, Is.GreaterThan(0));

        fixture.PublishInventory(1);
        fixture.PumpUntilIdle();
        Assert.That(services.TryMaterializeView(_recordView, "root", first.Snapshot.Basis.Revision, out var stale, out var staleMismatch), Is.False);
        Assert.That(staleMismatch, Is.True);
        Assert.That(stale, Is.Null);

        Assert.That(services.TryMaterializeView(_recordView, "root", null, out var fresh, out _), Is.True);
        Assert.That(services.TryMaterializeView(_recordView, "root", fresh!.Snapshot.Basis.Revision, out var pinned, out _), Is.True);
        Assert.That(pinned!.Snapshot.Basis.Revision, Is.EqualTo(fresh.Snapshot.Basis.Revision));
    }

    [Test]
    public void AnUnregisteredOrAgentViewFailsFast()
    {
        var fixture = BuildWithRecordView(new TestCanonicalStateCodec());
        AssertEx.Throws<KernelFaultException>(() => fixture.Runtime.RecordObservation.TryMaterializeView(new ViewContractRef(new ViewContractId("nope"), new ContractVersion(1, 0)), "root", null, out _, out _));
    }

    [Test]
    public void PinnedSnapshotsAreAddressedWhenTheCodecIsPresent()
    {
        var agentView = new ViewContractRef(new ViewContractId("agent-standard"), new ContractVersion(1, 0));
        var fixture = new KernelFixture(codec: new TestCanonicalStateCodec(), start: false);
        fixture.Runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(agentView, ViewFamily.Agent, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Runtime.Start(fixture.Executor);

        var observer = new RecordingSnapshotObserver();
        var operation = fixture.Runtime.Control.RequestSnapshot(agentView, KernelFixture._agent, "root", observer);
        fixture.PumpUntilIdle();
        Assert.That(observer.Pinned.Single().Snapshot.Snapshot.IsAddressed, Is.True);

        fixture.Runtime.Control.ReleaseSnapshot(operation);
        fixture.PumpUntilIdle();
    }

    [Test]
    public void LeasesAreStructuredAndIdempotent()
    {
        var fixture = BuildWithRecordView(new TestCanonicalStateCodec());
        var services = fixture.Runtime.RecordObservation;
        services.TryMaterializeView(_recordView, "root", null, out var materialization, out _);
        var recording = new OperationId("recording-1");

        Assert.That(services.TryLease(materialization!, recording), Is.EqualTo(LeaseAnswer.Retained));
        Assert.That(services.TryLease(materialization!, recording), Is.EqualTo(LeaseAnswer.Retained), "Put is idempotent by content");
        services.ReleaseRecording(recording);
    }

    [Test]
    public void ReleasingARecordingFreesOnlyItsOwnLeases()
    {
        var fixture = BuildWithRecordView(new TestCanonicalStateCodec(), stateStoreMaxTotalBytes: 700);
        fixture.Runtime.Registry.UpdateAttributes(fixture.SaveNode, ValueArray<NodeAttribute>.From(new[] { new NodeAttribute("label", FieldValue.Of(new string('x', 400)), Sensitivity.Standard) }), observer: null);
        fixture.PumpUntilIdle();

        var services = fixture.Runtime.RecordObservation;
        services.TryMaterializeView(_recordView, "root", null, out var first, out _);
        var older = new OperationId("recording-older");
        Assert.That(services.TryLease(first!, older), Is.EqualTo(LeaseAnswer.Retained));

        fixture.PublishInventory(1);
        fixture.PumpUntilIdle();
        services.TryMaterializeView(_recordView, "root", null, out var second, out _);
        var newer = new OperationId("recording-newer");
        Assert.That(services.TryLease(second!, newer), Is.EqualTo(LeaseAnswer.OverBudget), "another recording's evidence pin is never sacrificed for a new lease");

        services.ReleaseRecording(older);
        Assert.That(services.TryLease(second!, newer), Is.EqualTo(LeaseAnswer.Retained), "the released recording's blob is evictable, so the new lease fits");

        services.ReleaseRecording(older);
    }

    [Test]
    public void AnOverBoundBlobIsRefusedStructurally()
    {
        var fixture = BuildWithRecordView(new TestCanonicalStateCodec(), stateStoreMaxBlobBytes: 8);
        var services = fixture.Runtime.RecordObservation;
        services.TryMaterializeView(_recordView, "root", null, out var materialization, out _);

        Assert.That(services.TryLease(materialization!, new OperationId("recording-1")), Is.EqualTo(LeaseAnswer.OverBlobBound));
    }

    [Test]
    public void DiagnosticRetentionNeverFailsAnEvidenceLease()
    {
        var fixture = BuildWithRecordView(new TestCanonicalStateCodec(), stateStoreMaxTotalBytes: 700);
        fixture.Runtime.Registry.UpdateAttributes(fixture.SaveNode, ValueArray<NodeAttribute>.From(new[] { new NodeAttribute("label", FieldValue.Of(new string('x', 400)), Sensitivity.Standard) }), observer: null);
        fixture.PumpUntilIdle();
        Assert.That(fixture.Runtime.Timeline.Snapshot(_recorder), Is.Not.Empty, "the checkpoint holds the store's budget");

        fixture.PublishInventory(1);
        fixture.PumpUntilIdle();
        var services = fixture.Runtime.RecordObservation;
        services.TryMaterializeView(_recordView, "root", null, out var materialization, out _);

        Assert.That(services.TryLease(materialization!, new OperationId("recording-1")), Is.EqualTo(LeaseAnswer.Retained), "timeline pins release oldest-first before an evidence lease is refused");
        Assert.That(fixture.Runtime.Timeline.Snapshot(_recorder), Is.Empty, "the diagnostic entries were sacrificed for the evidence blob");
    }

    [Test]
    public void TheAfterBasisIsExactAndHeldUntilTheTerminalEvidenceCommits()
    {
        var coordinator = new ScriptedCoordinator { TerminalAnswer = EvidenceReadiness.Pending };
        var fixture = BuildWithRecordView(new TestCanonicalStateCodec(), coordinator: coordinator);
        fixture.Executor.OnExecute = _ => fixture.Runtime.Registry.UpdateAttributes(fixture.SaveNode, ValueArray<NodeAttribute>.From(new[] { new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard) }), observer: null);
        fixture.Submit("r1");
        fixture.PumpUntilIdle();
        fixture.Executor.CompleteLast(EffectResolution.Succeeded(new CompletionEvidence(KernelFixture._applied, CompletionEvidenceKind.Applied, default)));
        fixture.Pump();

        var services = fixture.Runtime.RecordObservation;
        Assert.That(services.TryGetAfterMaterialization(new RequestId("r1"), out var after), Is.True, "the terminal evidence is Pending, so the exact after-basis stays held");
        var label = after!.Materialization.Nodes.Single(node => node.Key.Value == "save").Attributes.Single(attribute => attribute.Name == "label");
        Assert.That(label.Value, Is.EqualTo(FieldValue.Of("Saved")));

        fixture.PublishInventory(9);
        fixture.Pump();
        services.TryGetAfterMaterialization(new RequestId("r1"), out var unchanged);
        Assert.That(unchanged!.Snapshot.Basis.Revision, Is.EqualTo(after.Snapshot.Basis.Revision));

        coordinator.TerminalAnswer = EvidenceReadiness.Ready;
        fixture.PumpUntilIdle();
        Assert.That(coordinator.Terminals.Single().AfterWatermark, Is.EqualTo(after.Snapshot.Basis.Revision), "the retained basis is exactly the E4 after-watermark");
        Assert.That(services.TryGetAfterMaterialization(new RequestId("r1"), out _), Is.False, "the commit releases the retained basis");
    }

    [Test]
    public void ZeroEffectTerminalsCarryAnAfterBasisToo()
    {
        var failingPrecondition = new PredicateDefinition(ValueArray<PredicateClause>.From(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("nodes/save/attributes/label"), ComparisonOperator.Eq, PredicateOperand.Of("NeverThisValue"))) }));
        var coordinator = new ScriptedCoordinator { TerminalAnswer = EvidenceReadiness.Pending };
        var fixture = new KernelFixture(codec: new TestCanonicalStateCodec(), invokePrecondition: failingPrecondition, coordinator: coordinator, start: false);
        fixture.Runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(_recordView, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Runtime.Start(fixture.Executor);

        fixture.Submit("r1");
        fixture.Pump();

        Assert.That(fixture.Runtime.RecordObservation.TryGetAfterMaterialization(new RequestId("r1"), out var after), Is.True);
        Assert.That(after!.Snapshot.IsAddressed, Is.True);
        Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Rejected(RejectionReason.PreconditionFailed)));
    }
}
