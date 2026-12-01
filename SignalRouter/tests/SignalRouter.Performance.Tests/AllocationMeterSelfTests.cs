using System;
using NUnit.Framework;

namespace SignalRouter.Performance.Tests;

/// <summary>
/// ハーネスは、何かを測る前に自分自身を証明します（計画 P0b）。ゼロをゼロとして読めない
/// メーターや、分かっている割り当てを見逃すメーターでは、あとの数字が全部
/// 意味のないものになってしまいます。
/// </summary>
[NonParallelizable]
public sealed class AllocationMeterSelfTests
{
    private static int _counter;

    [Test]
    public void AnAllocationFreeOperationMeasuresExactlyZero()
    {
        // 静的なラムダです。クロージャはなく、呼び出しごとの割り当てもありません。Interlocked で、
        // ループの中身が丸ごと最適化で消えてしまわないようにしています。
        var bytes = AllocationMeter.BytesPerOperation(static () =>
            System.Threading.Interlocked.Increment(ref _counter)
        );

        Assert.That(bytes, Is.EqualTo(0), "the meter must read a clean operation as exactly zero");
    }

    [Test]
    public void AKnownAllocationIsDetectedAtItsFullSize()
    {
        var bytes = AllocationMeter.BytesPerOperation(static () => Sink(new byte[128]));

        // ペイロードが128バイトで、それにオブジェクトのヘッダーが付きます。ヘッダーの正確な大きさは
        // ランタイムの都合なので、下限だけを確かめます。
        Assert.That(
            bytes,
            Is.GreaterThanOrEqualTo(128),
            "a 128-byte array must be visible in full"
        );
    }

    [Test]
    public void RoundingCanNeverHideASmallAllocation()
    {
        // 256回の繰り返しごとに小さい割り当てが1つあるケースです。天井の割り算では、操作ごとに
        // 少なくとも1バイトと報告しないといけません。切り捨てたゼロにはなりません。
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
        Action measure = () =>
            AllocationMeter.BytesPerOperation(static () => throw new FormatException("boom"));

        Assert.Throws<InvalidOperationException>(measure);
    }

    private static volatile byte[]? _sink;

    private static void Sink(byte[] array) => _sink = array;
}
