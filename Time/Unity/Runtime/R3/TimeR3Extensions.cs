using System;
using R3;

namespace UnityKits.Time
{
    public static class TimeR3Extensions
    {
        public static Observable<float> ObserveScale(this TimeChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new ScaleObservable(channel, replayCurrent);
        }

        public static Observable<float> ObserveEffectiveScale(this TimeChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new EffectiveScaleObservable(channel, replayCurrent);
        }

        public static Observable<bool> ObserveIsPaused(this TimeChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new IsPausedObservable(channel, replayCurrent);
        }

        public static Observable<bool> ObserveIsEffectivelyPaused(this TimeChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new IsEffectivelyPausedObservable(channel, replayCurrent);
        }

        public static Observable<bool> ObserveIsGloballyPaused<TChannels>(
            this Time<TChannels> time,
            bool replayCurrent = true
        )
            where TChannels : class, ITimeChannelSet, new()
        {
            if (time is null)
            {
                throw new ArgumentNullException(nameof(time));
            }

            return new IsGloballyPausedObservable<TChannels>(time, replayCurrent);
        }
    }
}
