using System.Collections.Immutable;
using System.Globalization;
using BenchmarkDotNet.Attributes;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Benchmarks;

// DisassemblyDiagnoserはこれらでは使わない。Advance()のダンプはカーネルの半分にまたがり説明にならないためで、個別最適化のマイクロベンチマークで使う

[MemoryDiagnoser]
public class IdleAdvanceBenchmarks
{
    [Params(0, 4096)]
    public int RetainedTerminals { get; set; }

    private BenchWorld _world = default!;

    [GlobalSetup]
    public void Setup()
    {
        _world = BenchWorld.Create(nodeCount: 64, withCodec: true);
        _world.FillTerminals(RetainedTerminals);
        _world.AdvanceUntilIdle();
    }

    [Benchmark]
    public AdvanceReport IdleAdvance() => _world.Advance();
}

[MemoryDiagnoser]
public class SubmitToTerminalBenchmarks
{
    private BenchWorld _world = default!;

    [IterationSetup]
    public void IterationSetup()
    {
        _world = BenchWorld.Create(nodeCount: 64, withCodec: true);
        _world.AdvanceUntilIdle();
    }

    [Benchmark(OperationsPerInvoke = 512)]
    public void SubmitToTerminal()
    {
        for (var i = 0; i < 512; i++)
        {
            _world.SubmitOne();
            _world.AdvanceUntilIdle();
        }
    }
}

[MemoryDiagnoser]
public class SnapshotBenchmarks
{
    [Params(64, 512, 2048)]
    public int Nodes { get; set; }

    [Params(true, false)]
    public bool WithCodec { get; set; }

    private BenchWorld _world = default!;

    [GlobalSetup]
    public void Setup()
    {
        _world = BenchWorld.Create(Nodes, WithCodec);
        _world.VerifySnapshotSucceeds(Nodes);
    }

    [Benchmark]
    public void PinAndRelease()
    {
        var operation = _world.RequestSnapshot();
        _world.AdvanceUntilIdle();
        _world.ReleaseSnapshot(operation);
        _world.AdvanceUntilIdle();
    }
}

[MemoryDiagnoser]
public class CanonicalEncodeBenchmarks
{
    [Params(64, 512, 2048)]
    public int Nodes { get; set; }

    private readonly DeterministicStateCodec _codec = new();

    private ObservationMaterialization _materialization = default!;

    [GlobalSetup]
    public void Setup()
    {
        var nodes = new MaterializedNode[Nodes];
        for (var i = 0; i < Nodes; i++)
        {
            var ordinal = i.ToString("D5", CultureInfo.InvariantCulture);
            nodes[i] = new MaterializedNode(new AuthorKey("node-" + ordinal), NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new MaterializedAttribute("label", FieldValue.Of("Label " + ordinal), redacted: false), new MaterializedAttribute("value", FieldValue.Of((long)i), redacted: false) }), ImmutableArray.CreateRange(new[] { new MaterializedCapability(BenchWorld.Invoke, available: true) }), visibleChildCount: 0);
        }

        _materialization = new ObservationMaterialization(new ObservationBasis(new RuntimeIncarnationId("bench-incarnation"), new SourceRevision(7), BenchWorld.AgentView, BenchWorld.AgentDomain, "root"), ImmutableArray.CreateRange(nodes), ImmutableArray.CreateRange(new[] { new MaterializedSource(new StateSourceKey("inventory"), new StateSourceContractRef(new StateSourceContractId("inventory"), new ContractVersion(1, 0)), ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(5L)) }), ImmutableArray<string>.Empty, omission: null) }), CoverageMap.Full);
    }

    [Benchmark]
    public CanonicalStateResult Encode() => _codec.Encode(_materialization);
}

[MemoryDiagnoser]
public class WaitReevaluationBenchmarks
{
    [Params(1, 256)]
    public int ArmedWaits { get; set; }

    private BenchWorld _world = default!;

    [GlobalSetup]
    public void Setup()
    {
        _world = BenchWorld.Create(nodeCount: 256, withCodec: true);
        _world.ArmWaits(ArmedWaits);
    }

    [Benchmark]
    public void PublishAndReevaluate()
    {
        _world.PublishInventory(5);
        _world.AdvanceUntilIdle();
    }
}
