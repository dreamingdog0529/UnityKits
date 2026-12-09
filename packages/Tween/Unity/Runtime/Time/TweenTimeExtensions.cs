using System;
using System.Runtime.CompilerServices;
using UnityKits.Time;

namespace UnityKits.Tween
{
    public static class TweenTimeExtensions
    {
        private static readonly ConditionalWeakTable<TimeChannel, TimeChannelClock> _clockCache =
            new ConditionalWeakTable<TimeChannel, TimeChannelClock>();

        public static TweenHandle WithTimeChannel(this TweenHandle handle, TimeChannel channel)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return handle.SetClock(GetOrCreateClock(channel));
        }

        public static TweenSequenceBuilder WithTimeChannel(this TweenSequenceBuilder builder, TimeChannel channel)
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return builder.SetClock(GetOrCreateClock(channel));
        }

        private static TimeChannelClock GetOrCreateClock(TimeChannel channel)
        {
            if (_clockCache.TryGetValue(channel, out var clock))
            {
                return clock;
            }

            clock = new TimeChannelClock(channel);
            _clockCache.Add(channel, clock);
            return clock;
        }

        private sealed class TimeChannelClock : ITweenClock
        {
            private readonly TimeChannel _channel;

            public TimeChannelClock(TimeChannel channel)
            {
                _channel = channel;
            }

            public float DeltaTime => _channel.DeltaTime;
        }
    }
}
