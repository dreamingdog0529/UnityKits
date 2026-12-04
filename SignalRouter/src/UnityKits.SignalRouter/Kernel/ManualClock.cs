using System;
using UnityKits.SignalRouter.Adapters;

namespace UnityKits.SignalRouter
{
    public sealed class ManualClock : IMonotonicClock
    {
        private long _ticks;

        public ManualClock(long initialTicks = 0)
        {
            _ticks = initialTicks;
        }

        public long Now => _ticks;

        public void Advance(long ticks)
        {
            if (ticks < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(ticks), "A monotonic clock cannot move backwards.");
            }

            _ticks += ticks;
        }

        public void Advance(TimeSpan delta)
        {
            if (delta < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(delta), "A monotonic clock cannot move backwards.");
            }

            _ticks += delta.Ticks;
        }

        public void Set(long ticks)
        {
            if (ticks < _ticks)
            {
                throw new ArgumentOutOfRangeException(nameof(ticks), "A monotonic clock cannot move backwards.");
            }

            _ticks = ticks;
        }
    }
}
