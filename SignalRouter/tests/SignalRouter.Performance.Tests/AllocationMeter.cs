using System;
using System.Threading;

namespace SignalRouter.Performance.Tests;

/// <summary>
/// 専用のスレッドで、操作ごとのマネージドな割り当てを正確に測るものです。
/// 性能トラックの「カーネルの所有者スレッドの割り当て」の範囲です（計画 D8）。測る対象の
/// デリゲートは新しいスレッド1つの上で同期的に動くので、
/// <see cref="GC.GetAllocatedBytesForCurrentThread"/> が観測するのは、そのコードの割り当て
/// だけで、プロセスのほかの部分のものは入りません。値は決定的で（タイミングではなく
/// 割り当てのカウンターです）、だからこそ、あとで正確にゼロであることの門番として使えます
/// （P6）。それまでは、呼び出し側は結果を特性の数字として扱います。見えるのは CoreCLR だけ
/// です。Mono や IL2CPP やネイティブの割り当ては、このメーターの外にあります
/// （BASELINE.md の注意書き）。
/// </summary>
public static class AllocationMeter
{
    public static long BytesPerOperation(
        Action operation,
        int warmupIterations = 64,
        int measuredIterations = 256
    )
    {
        if (operation == null)
        {
            throw new ArgumentNullException(nameof(operation));
        }

        if (warmupIterations < 1 || measuredIterations < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(measuredIterations),
                "Warmup and measured iterations are at least one."
            );
        }

        long total = 0;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                for (var i = 0; i < warmupIterations; i++)
                {
                    operation();
                }

                // 測る区間の前に落ち着かせます。暖機のゴミで起きた GC が、その区間の中に
                // 入り込まないようにするためです。
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();

                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < measuredIterations; i++)
                {
                    operation();
                }

                total = GC.GetAllocatedBytesForCurrentThread() - before;
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.IsBackground = true;
        thread.Start();
        thread.Join();

        if (failure != null)
        {
            throw new InvalidOperationException("The measured operation failed.", failure);
        }

        return (total + measuredIterations - 1) / measuredIterations;
    }
}
