using System;
using System.Threading;

namespace UnityKits.SignalRouter.Performance.Tests;

// このメーターが見えるのはCoreCLRだけにする。MonoやIL2CPPやネイティブの割り当ては、このメーターの外にあるため
public static class AllocationMeter
{
    public static long BytesPerOperation(Action operation, int warmupIterations = 64, int measuredIterations = 256)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (warmupIterations < 1 || measuredIterations < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(measuredIterations), "Warmup and measured iterations are at least one.");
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
