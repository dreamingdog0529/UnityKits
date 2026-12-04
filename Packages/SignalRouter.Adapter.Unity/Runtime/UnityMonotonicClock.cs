using System;
using System.Diagnostics;
using UnityKits.SignalRouter.Adapters;

namespace UnityKits.SignalRouter.Unity
{
    public sealed class UnityMonotonicClock : IMonotonicClock
    {
        public long Now => Stopwatch.GetTimestamp();

        public static long MillisecondsToTicks(int milliseconds)
        {
            return (long)(Stopwatch.Frequency * (milliseconds / 1000.0));
        }

        public static long TimeSpanToTicks(TimeSpan duration)
        {
            return (long)(Stopwatch.Frequency * duration.TotalSeconds);
        }
    }
}
