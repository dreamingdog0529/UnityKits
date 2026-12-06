using System;

namespace UnityKits.Time
{
    public static class TimeUnityExtensions
    {
        private const float MinDeltaTime = 0f;

        public static IDisposable AttachToPlayerLoop<TChannels>(
            this Time<TChannels> time,
            float maxDeltaTime = float.PositiveInfinity
        )
            where TChannels : class, ITimeChannelSet, new()
        {
            if (time is null)
            {
                throw new ArgumentNullException(nameof(time));
            }

            if (float.IsNaN(maxDeltaTime) || maxDeltaTime < MinDeltaTime)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxDeltaTime),
                    maxDeltaTime,
                    "Max delta time must be a non-negative number or positive infinity."
                );
            }

            return TimePlayerLoopDriver.Attach(time, maxDeltaTime);
        }
    }
}
