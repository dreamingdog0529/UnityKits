using System;
using System.Collections.Generic;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Time
{
    public static class TimeVContainerExtensions
    {
        public static TimeRegistrationBuilder<TChannels> RegisterTime<TChannels>(
            this IContainerBuilder builder,
            float maxDeltaTime = float.PositiveInfinity
        )
            where TChannels : class, ITimeChannelSet, new()
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var options = new TimeRegistrationOptions<TChannels>();
            options.SetMaxDeltaTime(maxDeltaTime);

            builder.Register(
                _ =>
                {
                    var time = new Time<TChannels>();
                    options.ApplyConfiguration(time);
                    return time;
                },
                Lifetime.Singleton
            );
            builder.Register(resolver => resolver.Resolve<Time<TChannels>>().Channels, Lifetime.Singleton);
            builder.RegisterEntryPoint(
                resolver => new TimeTickable<TChannels>(resolver.Resolve<Time<TChannels>>(), options),
                Lifetime.Singleton
            );

            return new TimeRegistrationBuilder<TChannels>(options);
        }
    }

    public sealed class TimeRegistrationBuilder<TChannels>
        where TChannels : class, ITimeChannelSet, new()
    {
        private readonly TimeRegistrationOptions<TChannels> _options;

        internal TimeRegistrationBuilder(TimeRegistrationOptions<TChannels> options)
        {
            _options = options;
        }

        public TimeRegistrationBuilder<TChannels> WithMaxDeltaTime(float maxDeltaTime)
        {
            _options.SetMaxDeltaTime(maxDeltaTime);
            return this;
        }

        public TimeRegistrationBuilder<TChannels> Configure(Action<Time<TChannels>> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _options.AddConfigure(configure);
            return this;
        }
    }

    internal sealed class TimeRegistrationOptions<TChannels>
        where TChannels : class, ITimeChannelSet, new()
    {
        private const float MinDeltaTime = 0f;

        private List<Action<Time<TChannels>>>? _configurers;

        public float MaxDeltaTime { get; private set; } = float.PositiveInfinity;

        public void SetMaxDeltaTime(float maxDeltaTime)
        {
            if (float.IsNaN(maxDeltaTime) || maxDeltaTime < MinDeltaTime)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxDeltaTime),
                    maxDeltaTime,
                    "Max delta time must be a non-negative number or positive infinity."
                );
            }

            MaxDeltaTime = maxDeltaTime;
        }

        public void AddConfigure(Action<Time<TChannels>> configure)
        {
            _configurers ??= new List<Action<Time<TChannels>>>(2);
            _configurers.Add(configure);
        }

        public void ApplyConfiguration(Time<TChannels> time)
        {
            if (_configurers is null)
            {
                return;
            }

            for (var i = 0; i < _configurers.Count; i++)
            {
                _configurers[i](time);
            }
        }
    }
}
