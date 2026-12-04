using BenchmarkDotNet.Attributes;
using UnityKits.SignalRouter;

namespace UnityKits.SignalRouter.Benchmarks;

[MemoryDiagnoser]
public class TraceRingBenchmarks
{
    private KernelTraceRing _ring = default!;

    private SemanticEvent _semanticEvent = default!;

    [GlobalSetup]
    public void Setup()
    {
        _ring = new KernelTraceRing(capacity: 8192, byteCapacity: 4 * 1024 * 1024);
        _semanticEvent = new SemanticEvent(new EventKind("StateTransition"), "bench-incarnation", EventCausation.None, new OperationId("req-1"), logicalOrder: 7, revision: 3, detailCode: null);
        for (var i = 0; i < 8200; i++)
        {
            _ring.Emit(_semanticEvent);
        }
    }

    [Benchmark]
    public void EmitAtCapacity() => _ring.Emit(_semanticEvent);
}
