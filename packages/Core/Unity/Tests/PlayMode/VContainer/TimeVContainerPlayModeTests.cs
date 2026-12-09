using System.Collections;
using NUnit.Framework;
using UnityEngine.TestTools;
using VContainer;

namespace UnityKits.Time.VContainer.Tests.PlayMode
{
    [TimeChannels]
    public sealed partial class VContainerPlayModeTimeChannels
    {
        public sealed partial class GameplayChannel
        {
            public sealed partial class HudChannel { }
        }
    }

    [TestFixture]
    public sealed class TimeVContainerPlayModeTests
    {
        private const int MaxWaitFrames = 15;

        [UnityTest]
        public IEnumerator RegisterTime_TicksChannelsInPlayMode()
        {
            var builder = new ContainerBuilder();
            builder.RegisterTime<VContainerPlayModeTimeChannels>();

            using var resolver = builder.Build();
            var channels = resolver.Resolve<VContainerPlayModeTimeChannels>();

            var waited = 0;
            while (channels.Gameplay.ElapsedTime <= 0d && waited < MaxWaitFrames)
            {
                waited++;
                yield return null;
            }

            Assert.That(channels.Gameplay.ElapsedTime, Is.GreaterThan(0d));
        }

        [UnityTest]
        public IEnumerator RegisterTime_WithMaxDeltaTime_ClampsDeltaTimeInPlayMode()
        {
            const float maxDelta = 0.0001f;
            var builder = new ContainerBuilder();
            builder.RegisterTime<VContainerPlayModeTimeChannels>().WithMaxDeltaTime(maxDelta);

            using var resolver = builder.Build();
            var channels = resolver.Resolve<VContainerPlayModeTimeChannels>();

            var waited = 0;
            while (channels.Gameplay.ElapsedTime <= 0d && waited < MaxWaitFrames)
            {
                waited++;
                yield return null;
            }

            Assert.That(channels.Gameplay.ElapsedTime, Is.GreaterThan(0d));
            Assert.That(channels.Gameplay.DeltaTime, Is.GreaterThan(0f));
            Assert.That(channels.Gameplay.DeltaTime, Is.LessThanOrEqualTo(maxDelta + 1e-6f));
        }
    }
}
