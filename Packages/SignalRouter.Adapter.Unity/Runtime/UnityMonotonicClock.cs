using System.Diagnostics;
using UnityKits.SignalRouter.AdapterSdk;

namespace UnityKits.SignalRouter.Adapter.Unity
{
    public sealed class UnityMonotonicClock : IMonotonicClock
    {
        public long Now => Stopwatch.GetTimestamp();

        public static long MillisecondsToTicks(int milliseconds)
        {
            return (long)(Stopwatch.Frequency * (milliseconds / 1000.0));
        }
    }
}
