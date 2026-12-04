using System;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Time
{
    public static class TimeVContainerExtensions
    {
        private const float MinDeltaTime = 0f;

        public static void RegisterTime<TChannels>(this IContainerBuilder builder, float maxDeltaTime = float.PositiveInfinity)
            where TChannels : class, ITimeChannelSet, new()
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (float.IsNaN(maxDeltaTime) || maxDeltaTime < MinDeltaTime)
            {
                throw new ArgumentOutOfRangeException(nameof(maxDeltaTime), maxDeltaTime, "Max delta time must be a non-negative number or positive infinity.");
            }

            builder.Register(_ => new Time<TChannels>(), Lifetime.Singleton);
            builder.Register(resolver => resolver.Resolve<Time<TChannels>>().Channels, Lifetime.Singleton);
            builder.RegisterEntryPoint(resolver => new TimeTickable<TChannels>(resolver.Resolve<Time<TChannels>>(), maxDeltaTime), Lifetime.Singleton);
        }
    }
}
