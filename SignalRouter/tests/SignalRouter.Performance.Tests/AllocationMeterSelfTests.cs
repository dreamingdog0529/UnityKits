using System;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Performance.Tests;

// ハーネスは、何かを測る前に自分自身を証明する。ゼロをゼロとして読めないメーターでは、あとの数字が全部意味のないものになるため
[NonParallelizable]
public sealed class AllocationMeterSelfTests
{
    private static int _counter;

    [Test]
    public void AnAllocationFreeOperationMeasuresExactlyZero()
    {
        var bytes = AllocationMeter.BytesPerOperation(static () => System.Threading.Interlocked.Increment(ref _counter));

        Assert.That(bytes, Is.EqualTo(0), "the meter must read a clean operation as exactly zero");
    }

    [Test]
    public void AKnownAllocationIsDetectedAtItsFullSize()
    {
        var bytes = AllocationMeter.BytesPerOperation(static () => Sink(new byte[128]));

        Assert.That(bytes, Is.GreaterThanOrEqualTo(128), "a 128-byte array must be visible in full");
    }

    [Test]
    public void RoundingCanNeverHideASmallAllocation()
    {
        var iteration = 0;
        var bytes = AllocationMeter.BytesPerOperation(
            () =>
            {
                iteration++;
                if (iteration % 256 == 0)
                {
                    Sink(new byte[16]);
                }
            },
            warmupIterations: 256,
            measuredIterations: 256
        );

        Assert.That(bytes, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void AFailingOperationSurfacesTheFailure()
    {
        Action measure = () => AllocationMeter.BytesPerOperation(static () => throw new FormatException("boom"));

        Assert.Throws<InvalidOperationException>(measure);
    }

    private static volatile byte[]? _sink;

    private static void Sink(byte[] array) => _sink = array;
}
