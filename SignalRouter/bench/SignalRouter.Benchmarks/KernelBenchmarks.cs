using System.Globalization;
using BenchmarkDotNet.Attributes;
using SignalRouter.AdapterSdk;
using SignalRouter.Codec.CanonicalState;
using SignalRouter.Contracts;

namespace SignalRouter.Benchmarks;

// カーネル操作全体を測るマクロベンチマークです。ここでは MemoryDiagnoser が
// 要の診断になります（性能トラックの第一の指標は、操作あたりの
// 割り当てバイト数です）。DisassemblyDiagnoser はこれらではあえて切っています。
// Pump() のダンプはカーネルの半分にまたがって何の説明にもならないからです。そちらは
// 個別の最適化に付けるマイクロベンチマークのほうで使います（plan P1 以降）。

[MemoryDiagnoser]
public class IdlePumpBenchmarks
{
    [Params(0, 4096)]
    public int RetainedTerminals { get; set; }

    private BenchWorld _world = default!;

    [GlobalSetup]
    public void Setup()
    {
        _world = BenchWorld.Create(nodeCount: 64, withCodec: true);
        _world.FillTerminals(RetainedTerminals);
        _world.PumpUntilIdle();
    }

    [Benchmark]
    public PumpReport IdlePump() => _world.Pump();
}

[MemoryDiagnoser]
public class SubmitToTerminalBenchmarks
{
    private BenchWorld _world = default!;

    [IterationSetup]
    public void IterationSetup()
    {
        _world = BenchWorld.Create(nodeCount: 64, withCodec: true);
        // 最初のチェックポイントを落ち着かせておきます（ブートストラップのリビジョンは
        // 最初の pump で実体化とエンコードが走るので、それを済ませてから測ることで、
        // 計測区間には submit の仕事だけが入るようにします。
        _world.PumpUntilIdle();
    }

    [Benchmark(OperationsPerInvoke = 512)]
    public void SubmitToTerminal()
    {
        for (var i = 0; i < 512; i++)
        {
            _world.SubmitOne();
            _world.PumpUntilIdle();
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
        _world.PumpUntilIdle();
        _world.ReleaseSnapshot(operation);
        _world.PumpUntilIdle();
    }
}

[MemoryDiagnoser]
public class CanonicalEncodeBenchmarks
{
    [Params(64, 512, 2048)]
    public int Nodes { get; set; }

    private readonly CanonicalStateCodec _codec = new();

    private ObservationMaterialization _materialization = default!;

    [GlobalSetup]
    public void Setup()
    {
        var nodes = new MaterializedNode[Nodes];
        for (var i = 0; i < Nodes; i++)
        {
            var ordinal = i.ToString("D5", CultureInfo.InvariantCulture);
            nodes[i] = new MaterializedNode(
                new AuthorKey("node-" + ordinal),
                NodeRole.Button,
                parent: null,
                ValueArray<MaterializedAttribute>.From(
                    new[]
                    {
                        new MaterializedAttribute(
                            "label",
                            FieldValue.Of("Label " + ordinal),
                            redacted: false
                        ),
                        new MaterializedAttribute("value", FieldValue.Of((long)i), redacted: false),
                    }
                ),
                ValueArray<MaterializedCapability>.From(
                    new[] { new MaterializedCapability(BenchWorld.Invoke, available: true) }
                ),
                visibleChildCount: 0
            );
        }

        _materialization = new ObservationMaterialization(
            new ObservationBasis(
                new RuntimeIncarnationId("bench-incarnation"),
                new SourceRevision(7),
                BenchWorld.AgentView,
                BenchWorld.AgentDomain,
                "root"
            ),
            ValueArray<MaterializedNode>.From(nodes),
            ValueArray<MaterializedSource>.From(
                new[]
                {
                    new MaterializedSource(
                        new StateSourceKey("inventory"),
                        new StateSourceContractRef(
                            new StateSourceContractId("inventory"),
                            new ContractVersion(1, 0)
                        ),
                        ValueArray<NamedField>.From(
                            new[] { new NamedField("count", FieldValue.Of(5L)) }
                        ),
                        ValueArray<string>.Empty,
                        omission: null
                    ),
                }
            ),
            CompletenessMap.Complete
        );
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
        _world.PumpUntilIdle();
    }
}
