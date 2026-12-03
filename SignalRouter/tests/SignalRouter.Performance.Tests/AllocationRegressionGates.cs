using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter.Benchmarks;

namespace UnityKits.SignalRouter.Performance.Tests;

[NonParallelizable]
[Category("AllocationGate")]
public sealed class AllocationRegressionGates
{
    [Test]
    public void IdleAdvanceAllocationIsIndependentOfRetainedTerminals()
    {
        var pristine = BenchWorld.Create(nodeCount: 64, withCodec: true);
        pristine.AdvanceUntilIdle();
        var loaded = BenchWorld.Create(nodeCount: 64, withCodec: true);
        loaded.FillTerminals(4096);
        loaded.AdvanceUntilIdle();

        var pristineBytes = AllocationMeter.BytesPerOperation(() => pristine.Advance());
        var loadedBytes = AllocationMeter.BytesPerOperation(() => loaded.Advance());

        TestContext.Out.WriteLine($"[allocation-gate] idle pump: pristine {pristineBytes} B/op, " + $"4096 retained terminals {loadedBytes} B/op");
        Assert.That(loadedBytes, Is.EqualTo(pristineBytes), "the quiescent pump must not allocate proportionally to retained state (plan L0)");
    }

    [Test]
    public void IdleAdvanceAllocatesOnlyTheAdvanceReport()
    {
        var world = BenchWorld.Create(nodeCount: 64, withCodec: true);
        world.AdvanceUntilIdle();

        var bytes = AllocationMeter.BytesPerOperation(() => world.Advance());

        TestContext.Out.WriteLine($"[allocation-gate] idle pump absolute: {bytes} B/op");
        Assert.That(bytes, Is.EqualTo(0), "the report is a value type: the quiescent pump allocates nothing (L0)");
    }

    [Test]
    public void TraceRingEmitAtCapacityAllocatesZero()
    {
        var ring = new UnityKits.SignalRouter.KernelTraceRing(capacity: 8192, byteCapacity: 4 * 1024 * 1024);
        var semanticEvent = new UnityKits.SignalRouter.SemanticEvent(new UnityKits.SignalRouter.EventKind("StateTransition"), new UnityKits.SignalRouter.RuntimeIncarnationId("gate-incarnation"), UnityKits.SignalRouter.EventCausation.None, detailCode: "GateProbe");
        for (var i = 0; i < 8300; i++)
        {
            ring.Emit(semanticEvent);
        }

        var bytes = AllocationMeter.BytesPerOperation(() => ring.Emit(semanticEvent));

        TestContext.Out.WriteLine($"[allocation-gate] trace ring emit at capacity: {bytes} B/op");
        Assert.That(bytes, Is.EqualTo(0), "emission at capacity is eviction by slot reuse, never a rebuild");
    }

    [Test]
    public void AggregateConstructionFromSortedInputAllocatesOnlyTheObject()
    {
        var attributes = System.Collections.Immutable.ImmutableArray.CreateRange(new[] { new UnityKits.SignalRouter.MaterializedAttribute("label", UnityKits.SignalRouter.Predicates.FieldValue.Of("x"), redacted: false), new UnityKits.SignalRouter.MaterializedAttribute("value", UnityKits.SignalRouter.Predicates.FieldValue.Of(1L), redacted: false) });
        var capabilities = System.Collections.Immutable.ImmutableArray.CreateRange(new[] { new UnityKits.SignalRouter.MaterializedCapability(new UnityKits.SignalRouter.CapabilityRef(new UnityKits.SignalRouter.CapabilityId("Invoke"), new UnityKits.SignalRouter.ContractVersion(1, 0)), available: true) });
        var key = new UnityKits.SignalRouter.AuthorKey("n");
        var role = UnityKits.SignalRouter.NodeRole.Button;
        object? sink = null;

        var bytes = AllocationMeter.BytesPerOperation(() => sink = new UnityKits.SignalRouter.MaterializedNode(key, role, null, attributes, capabilities, 0));

        TestContext.Out.WriteLine($"[allocation-gate] sorted-input node construction: {bytes} B/op (sink: {sink != null})");
        Assert.That(bytes, Is.EqualTo(72), "one MaterializedNode instance; the input arrays are kept, never re-copied");
    }

    [Test]
    public void MaterializationLookupAllocatesZero()
    {
        var world = BenchWorld.Create(nodeCount: 512, withCodec: true);
        world.VerifySnapshotSucceeds(expectedNodes: 512);
        var observer = new CollectingSnapshotObserver();
        world.Runtime.Control.RequestSnapshot(BenchWorld.AgentView, BenchWorld.Agent, "root", observer);
        world.AdvanceUntilIdle();
        var lookup = observer._last!.Lookup;
        var present = new UnityKits.SignalRouter.Predicates.FieldPath("nodes/node-00300/attributes/label");
        var missing = new UnityKits.SignalRouter.Predicates.FieldPath("nodes/never-registered/attributes/label");
        var sourceField = new UnityKits.SignalRouter.Predicates.FieldPath("sources/inventory/count");
        var children = new UnityKits.SignalRouter.Predicates.FieldPath("nodes/node-00300/children");

        var incompleteLookup = new UnityKits.SignalRouter.MaterializationLookup(new UnityKits.SignalRouter.ObservationMaterialization(new UnityKits.SignalRouter.ObservationBasis(new UnityKits.SignalRouter.RuntimeIncarnationId("gate-incarnation"), new UnityKits.SignalRouter.SourceRevision(1), BenchWorld.AgentView, BenchWorld.AgentDomain, "root"), System.Collections.Immutable.ImmutableArray<UnityKits.SignalRouter.MaterializedNode>.Empty, System.Collections.Immutable.ImmutableArray<UnityKits.SignalRouter.MaterializedSource>.Empty, UnityKits.SignalRouter.CoverageMap.From(new[] { new UnityKits.SignalRouter.CoverageEntry(new UnityKits.SignalRouter.Predicates.FieldPath("nodes/virtual"), UnityKits.SignalRouter.Predicates.CoverageReason.Virtualized), new UnityKits.SignalRouter.CoverageEntry(new UnityKits.SignalRouter.Predicates.FieldPath("nodes/virtual/attributes/label"), UnityKits.SignalRouter.Predicates.CoverageReason.Redacted), new UnityKits.SignalRouter.CoverageEntry(new UnityKits.SignalRouter.Predicates.FieldPath("sources/gone"), UnityKits.SignalRouter.Predicates.CoverageReason.SourceUnavailable) }, maxEntries: 8)));
        var underRegion = new UnityKits.SignalRouter.Predicates.FieldPath("nodes/virtual/attributes/value");
        var noRegion = new UnityKits.SignalRouter.Predicates.FieldPath("nodes/other/attributes/value");

        var bytes = AllocationMeter.BytesPerOperation(() =>
        {
            lookup.Lookup(present);
            lookup.Lookup(missing);
            lookup.Lookup(sourceField);
            lookup.CountCollection(children);
            incompleteLookup.Lookup(underRegion);
            incompleteLookup.Lookup(noRegion);
        });

        TestContext.Out.WriteLine($"[allocation-gate] six lookups incl. coverage walk: {bytes} B/op");
        Assert.That(bytes, Is.EqualTo(0), "lookups parse by span and search sorted lists in place");
    }

    private sealed class CollectingSnapshotObserver : UnityKits.SignalRouter.ISnapshotObserver
    {
        internal UnityKits.SignalRouter.PinnedSnapshot? _last;

        public void OnPinned(UnityKits.SignalRouter.OperationId operation, UnityKits.SignalRouter.PinnedSnapshot snapshot) => _last = snapshot;

        public void OnRefused(UnityKits.SignalRouter.OperationId operation, string reasonCode) => throw new System.InvalidOperationException("Snapshot refused: " + reasonCode);
    }

    [Test]
    public void WaitReevaluationAllocationIsSharedAcrossWaitsOfADomain()
    {
        var single = BenchWorld.Create(nodeCount: 256, withCodec: true);
        single.ArmWaits(1);
        var many = BenchWorld.Create(nodeCount: 256, withCodec: true);
        many.ArmWaits(256);

        var singleBytes = AllocationMeter.BytesPerOperation(
            () =>
            {
                single.PublishInventory(5);
                single.AdvanceUntilIdle();
            },
            warmupIterations: 16,
            measuredIterations: 64
        );
        var manyBytes = AllocationMeter.BytesPerOperation(
            () =>
            {
                many.PublishInventory(5);
                many.AdvanceUntilIdle();
            },
            warmupIterations: 16,
            measuredIterations: 64
        );

        TestContext.Out.WriteLine($"[allocation-gate] revision advance: 1 wait {singleBytes} B/op, 256 waits {manyBytes} B/op");
        Assert.That(manyBytes, Is.LessThan(2 * singleBytes), "the evaluation read is shared per domain; per-wait re-materialization would be ~96x");
    }
}
