using NUnit.Framework;
using SignalRouter.Benchmarks;

namespace SignalRouter.Performance.Tests;

[NonParallelizable]
[Category("AllocationGate")]
public sealed class AllocationRegressionGates
{
    [Test]
    public void IdlePumpAllocationIsIndependentOfRetainedTerminals()
    {
        var pristine = BenchWorld.Create(nodeCount: 64, withCodec: true);
        pristine.PumpUntilIdle();
        var loaded = BenchWorld.Create(nodeCount: 64, withCodec: true);
        loaded.FillTerminals(4096);
        loaded.PumpUntilIdle();

        var pristineBytes = AllocationMeter.BytesPerOperation(() => pristine.Pump());
        var loadedBytes = AllocationMeter.BytesPerOperation(() => loaded.Pump());

        TestContext.Out.WriteLine(
            $"[allocation-gate] idle pump: pristine {pristineBytes} B/op, "
                + $"4096 retained terminals {loadedBytes} B/op"
        );
        Assert.That(
            loadedBytes,
            Is.EqualTo(pristineBytes),
            "the quiescent pump must not allocate proportionally to retained state (plan L0)"
        );
    }

    [Test]
    public void IdlePumpAllocatesOnlyThePumpReport()
    {
        var world = BenchWorld.Create(nodeCount: 64, withCodec: true);
        world.PumpUntilIdle();

        var bytes = AllocationMeter.BytesPerOperation(() => world.Pump());

        TestContext.Out.WriteLine($"[allocation-gate] idle pump absolute: {bytes} B/op");
        Assert.That(
            bytes,
            Is.EqualTo(0),
            "the report is a value type: the quiescent pump allocates nothing (L0)"
        );
    }

    [Test]
    public void TraceRingEmitAtCapacityAllocatesZero()
    {
        var ring = new SignalRouter.Kernel.KernelTraceRing(
            capacity: 8192,
            byteCapacity: 4 * 1024 * 1024
        );
        var semanticEvent = new SignalRouter.Contracts.SemanticEvent(
            new SignalRouter.Contracts.EventKind("StateTransition"),
            new SignalRouter.Contracts.RuntimeIncarnationId("gate-incarnation"),
            SignalRouter.Contracts.EventCausation.None,
            detailCode: "GateProbe"
        );
        for (var i = 0; i < 8300; i++)
        {
            ring.Emit(semanticEvent);
        }

        var bytes = AllocationMeter.BytesPerOperation(() => ring.Emit(semanticEvent));

        TestContext.Out.WriteLine($"[allocation-gate] trace ring emit at capacity: {bytes} B/op");
        Assert.That(
            bytes,
            Is.EqualTo(0),
            "emission at capacity is eviction by slot reuse, never a rebuild"
        );
    }

    [Test]
    public void AggregateConstructionFromSortedInputAllocatesOnlyTheObject()
    {
        var attributes =
            SignalRouter.Contracts.ValueArray<SignalRouter.Contracts.MaterializedAttribute>.From(
                new[]
                {
                    new SignalRouter.Contracts.MaterializedAttribute(
                        "label",
                        SignalRouter.Contracts.FieldValue.Of("x"),
                        redacted: false
                    ),
                    new SignalRouter.Contracts.MaterializedAttribute(
                        "value",
                        SignalRouter.Contracts.FieldValue.Of(1L),
                        redacted: false
                    ),
                }
            );
        var capabilities =
            SignalRouter.Contracts.ValueArray<SignalRouter.Contracts.MaterializedCapability>.From(
                new[]
                {
                    new SignalRouter.Contracts.MaterializedCapability(
                        new SignalRouter.Contracts.CapabilityContractRef(
                            new SignalRouter.Contracts.CapabilityContractId("Invoke"),
                            new SignalRouter.Contracts.ContractVersion(1, 0)
                        ),
                        available: true
                    ),
                }
            );
        var key = new SignalRouter.Contracts.AuthorKey("n");
        var role = SignalRouter.Contracts.NodeRole.Button;
        object? sink = null;

        var bytes = AllocationMeter.BytesPerOperation(() =>
            sink = new SignalRouter.Contracts.MaterializedNode(
                key,
                role,
                null,
                attributes,
                capabilities,
                0
            )
        );

        TestContext.Out.WriteLine(
            $"[allocation-gate] sorted-input node construction: {bytes} B/op (sink: {sink != null})"
        );
        Assert.That(
            bytes,
            Is.EqualTo(72),
            "one MaterializedNode instance; the input arrays are kept, never re-copied"
        );
    }

    [Test]
    public void MaterializationLookupAllocatesZero()
    {
        var world = BenchWorld.Create(nodeCount: 512, withCodec: true);
        world.VerifySnapshotSucceeds(expectedNodes: 512);
        var observer = new CollectingSnapshotObserver();
        world.Runtime.Control.RequestSnapshot(
            BenchWorld.AgentView,
            BenchWorld.Agent,
            "root",
            observer
        );
        world.PumpUntilIdle();
        var lookup = observer._last!.Lookup;
        var present = new SignalRouter.Contracts.FieldPath("nodes/node-00300/attributes/label");
        var missing = new SignalRouter.Contracts.FieldPath(
            "nodes/never-registered/attributes/label"
        );
        var sourceField = new SignalRouter.Contracts.FieldPath("sources/inventory/count");
        var children = new SignalRouter.Contracts.FieldPath("nodes/node-00300/children");

        // 完全性のエントリが入った、別のマテリアライゼーションです。最長一致のループも割り当て
        // なしでないといけません。上のスナップショットの世界は完全だと確かめてあるので、その
        // ループを通ることがありません。
        var incompleteLookup = new SignalRouter.Contracts.MaterializationLookup(
            new SignalRouter.Contracts.ObservationMaterialization(
                new SignalRouter.Contracts.ObservationBasis(
                    new SignalRouter.Contracts.RuntimeIncarnationId("gate-incarnation"),
                    new SignalRouter.Contracts.SourceRevision(1),
                    BenchWorld.AgentView,
                    BenchWorld.AgentDomain,
                    "root"
                ),
                SignalRouter.Contracts.ValueArray<SignalRouter.Contracts.MaterializedNode>.Empty,
                SignalRouter.Contracts.ValueArray<SignalRouter.Contracts.MaterializedSource>.Empty,
                SignalRouter.Contracts.CompletenessMap.From(
                    new[]
                    {
                        new SignalRouter.Contracts.CompletenessEntry(
                            new SignalRouter.Contracts.FieldPath("nodes/virtual"),
                            SignalRouter.Contracts.CompletenessReason.Virtualized
                        ),
                        new SignalRouter.Contracts.CompletenessEntry(
                            new SignalRouter.Contracts.FieldPath("nodes/virtual/attributes/label"),
                            SignalRouter.Contracts.CompletenessReason.Redacted
                        ),
                        new SignalRouter.Contracts.CompletenessEntry(
                            new SignalRouter.Contracts.FieldPath("sources/gone"),
                            SignalRouter.Contracts.CompletenessReason.SourceUnavailable
                        ),
                    },
                    maxEntries: 8
                )
            )
        );
        var underRegion = new SignalRouter.Contracts.FieldPath("nodes/virtual/attributes/value");
        var noRegion = new SignalRouter.Contracts.FieldPath("nodes/other/attributes/value");

        var bytes = AllocationMeter.BytesPerOperation(() =>
        {
            lookup.Lookup(present);
            lookup.Lookup(missing);
            lookup.Lookup(sourceField);
            lookup.CountCollection(children);
            incompleteLookup.Lookup(underRegion);
            incompleteLookup.Lookup(noRegion);
        });

        TestContext.Out.WriteLine(
            $"[allocation-gate] six lookups incl. completeness walk: {bytes} B/op"
        );
        Assert.That(bytes, Is.EqualTo(0), "lookups parse by span and search sorted lists in place");
    }

    private sealed class CollectingSnapshotObserver : SignalRouter.Kernel.ISnapshotObserver
    {
        internal SignalRouter.Kernel.PinnedSnapshot? _last;

        public void OnPinned(
            SignalRouter.Contracts.OperationId operation,
            SignalRouter.Kernel.PinnedSnapshot snapshot
        ) => _last = snapshot;

        public void OnRefused(SignalRouter.Contracts.OperationId operation, string reasonCode) =>
            throw new System.InvalidOperationException("Snapshot refused: " + reasonCode);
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
                single.PumpUntilIdle();
            },
            warmupIterations: 16,
            measuredIterations: 64
        );
        var manyBytes = AllocationMeter.BytesPerOperation(
            () =>
            {
                many.PublishInventory(5);
                many.PumpUntilIdle();
            },
            warmupIterations: 16,
            measuredIterations: 64
        );

        TestContext.Out.WriteLine(
            $"[allocation-gate] revision advance: 1 wait {singleBytes} B/op, 256 waits {manyBytes} B/op"
        );
        Assert.That(
            manyBytes,
            Is.LessThan(2 * singleBytes),
            "the evaluation read is shared per domain; per-wait re-materialization would be ~96x"
        );
    }
}
