using BenchmarkDotNet.Attributes;
using SignalRouter.Contracts;
using SignalRouter.Kernel;

namespace SignalRouter.Benchmarks;

[MemoryDiagnoser]
public class TraceRingBenchmarks
{
    private KernelTraceRing _ring = default!;

    private SemanticEvent _semanticEvent = default!;

    [GlobalSetup]
    public void Setup()
    {
        _ring = new KernelTraceRing(capacity: 8192, byteCapacity: 4 * 1024 * 1024);
        _semanticEvent = new SemanticEvent(
            new EventKind("StateTransition"),
            new RuntimeIncarnationId("bench-incarnation"),
            EventCausation.None,
            new RequestId("req-1"),
            operation: null,
            new LogicalOrder(7),
            new SourceRevision(3),
            detailCode: null
        );
        for (var i = 0; i < 8200; i++)
        {
            _ring.Emit(_semanticEvent);
        }
    }

    [Benchmark]
    public void EmitAtCapacity() => _ring.Emit(_semanticEvent);
}
