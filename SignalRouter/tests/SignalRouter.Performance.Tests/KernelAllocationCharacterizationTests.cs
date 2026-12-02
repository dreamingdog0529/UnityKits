using NUnit.Framework;
using UnityKits.SignalRouter.Benchmarks;

namespace UnityKits.SignalRouter.Performance.Tests;

[NonParallelizable]
[Category("AllocationCharacterization")]
public sealed class KernelAllocationCharacterizationTests
{
    [Test]
    public void BenchWorldMaterializesFullyWithoutTruncation()
    {
        var world = BenchWorld.Create(nodeCount: 2048, withCodec: true);

        world.VerifySnapshotSucceeds(expectedNodes: 2048);
    }

    [Test]
    public void IdlePump()
    {
        var world = BenchWorld.Create(nodeCount: 64, withCodec: true);
        world.PumpUntilIdle();

        var bytes = AllocationMeter.BytesPerOperation(() => world.Pump());

        Report(nameof(IdlePump), bytes);
        Assert.That(bytes, Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void IdlePumpWithRetainedTerminals()
    {
        var world = BenchWorld.Create(nodeCount: 64, withCodec: true);
        world.FillTerminals(1024);
        world.PumpUntilIdle();

        var bytes = AllocationMeter.BytesPerOperation(() => world.Pump());

        Report(nameof(IdlePumpWithRetainedTerminals), bytes);
        Assert.That(bytes, Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void SubmitToZeroEffectTerminal()
    {
        var world = BenchWorld.Create(nodeCount: 64, withCodec: true);
        world.PumpUntilIdle();

        var bytes = AllocationMeter.BytesPerOperation(
            () =>
            {
                world.SubmitOne();
                world.PumpUntilIdle();
            },
            warmupIterations: 32,
            measuredIterations: 128
        );

        Report(nameof(SubmitToZeroEffectTerminal), bytes);
        Assert.That(bytes, Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void SnapshotPinAndRelease512Nodes()
    {
        var world = BenchWorld.Create(nodeCount: 512, withCodec: true);
        world.VerifySnapshotSucceeds(expectedNodes: 512);

        var bytes = AllocationMeter.BytesPerOperation(
            () =>
            {
                var operation = world.RequestSnapshot();
                world.PumpUntilIdle();
                world.ReleaseSnapshot(operation);
                world.PumpUntilIdle();
            },
            warmupIterations: 16,
            measuredIterations: 64
        );

        Report(nameof(SnapshotPinAndRelease512Nodes), bytes);
        Assert.That(bytes, Is.GreaterThanOrEqualTo(0));
    }

    private static void Report(string operation, long bytes) => TestContext.Out.WriteLine($"[allocation-characterization] {operation}: {bytes} B/op (non-gating; see bench/BASELINE.md)");
}
