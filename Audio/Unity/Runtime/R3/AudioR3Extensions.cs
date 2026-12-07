using System;
using R3;

namespace UnityKits.Audio
{
    public static class AudioR3Extensions
    {
        public static Observable<float> ObserveVolume(this AudioChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new ChannelStateObservable<float>(
                channel,
                static c => c.Volume,
                static (c, h) => c.VolumeChanged += h,
                static (c, h) => c.VolumeChanged -= h,
                replayCurrent
            );
        }

        public static Observable<float> ObserveEffectiveVolume(this AudioChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new ChannelStateObservable<float>(
                channel,
                static c => c.EffectiveVolume,
                static (c, h) => c.EffectiveVolumeChanged += h,
                static (c, h) => c.EffectiveVolumeChanged -= h,
                replayCurrent
            );
        }

        public static Observable<bool> ObserveIsMuted(this AudioChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new ChannelStateObservable<bool>(
                channel,
                static c => c.IsMuted,
                static (c, h) => c.IsMutedChanged += h,
                static (c, h) => c.IsMutedChanged -= h,
                replayCurrent
            );
        }

        public static Observable<bool> ObserveIsEffectivelyMuted(this AudioChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new ChannelStateObservable<bool>(
                channel,
                static c => c.IsEffectivelyMuted,
                static (c, h) => c.IsEffectivelyMutedChanged += h,
                static (c, h) => c.IsEffectivelyMutedChanged -= h,
                replayCurrent
            );
        }

        public static Observable<bool> ObserveIsPaused(this AudioChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new ChannelStateObservable<bool>(
                channel,
                static c => c.IsPaused,
                static (c, h) => c.IsPausedChanged += h,
                static (c, h) => c.IsPausedChanged -= h,
                replayCurrent
            );
        }

        public static Observable<bool> ObserveIsEffectivelyPaused(this AudioChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new ChannelStateObservable<bool>(
                channel,
                static c => c.IsEffectivelyPaused,
                static (c, h) => c.IsEffectivelyPausedChanged += h,
                static (c, h) => c.IsEffectivelyPausedChanged -= h,
                replayCurrent
            );
        }

        public static Observable<float> ObservePitch(this AudioChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new ChannelStateObservable<float>(
                channel,
                static c => c.Pitch,
                static (c, h) => c.PitchChanged += h,
                static (c, h) => c.PitchChanged -= h,
                replayCurrent
            );
        }

        public static Observable<float> ObserveEffectivePitch(this AudioChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new ChannelStateObservable<float>(
                channel,
                static c => c.EffectivePitch,
                static (c, h) => c.EffectivePitchChanged += h,
                static (c, h) => c.EffectivePitchChanged -= h,
                replayCurrent
            );
        }

        public static Observable<bool> ObserveIsPlaying(this AudioChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new ChannelStateObservable<bool>(
                channel,
                static c => c.IsPlaying,
                static (c, h) => c.IsPlayingChanged += h,
                static (c, h) => c.IsPlayingChanged -= h,
                replayCurrent
            );
        }

        public static Observable<string?> ObserveCurrentAddress(this AudioChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new ChannelStateObservable<string?>(
                channel,
                static c => c.CurrentAddress,
                static (c, h) => c.CurrentAddressChanged += h,
                static (c, h) => c.CurrentAddressChanged -= h,
                replayCurrent
            );
        }

        public static Observable<AudioPlaybackEvent> ObservePlayed(this AudioChannel channel)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new ChannelPlayedObservable(channel);
        }

        public static Observable<Unit> ObserveStopped(this AudioChannel channel)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new ChannelStoppedObservable(channel);
        }
    }
}
