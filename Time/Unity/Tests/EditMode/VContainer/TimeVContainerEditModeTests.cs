using System;
using System.Collections.Generic;
using NUnit.Framework;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Time.VContainer.Tests.EditMode
{
    [TimeChannels]
    public sealed partial class VContainerEditModeTimeChannels
    {
        public sealed partial class GameplayChannel
        {
            public sealed partial class HudChannel { }
        }
    }

    [TestFixture]
    public sealed class TimeVContainerEditModeTests
    {
        private const float Tolerance = 0.0001f;

        [Test]
        public void VContainerAdapter_RegistersTimeAndChannelsAsSingletons()
        {
            var order = new List<int>();
            var builder = new ContainerBuilder();
            builder
                .RegisterTime<VContainerEditModeTimeChannels>()
                .WithMaxDeltaTime(0.05f)
                .Configure(t =>
                {
                    order.Add(1);
                    t.Channels.Gameplay.Scale = 0.25f;
                })
                .Configure(t =>
                {
                    order.Add(2);
                    t.Channels.Gameplay.Scale = 0.5f;
                });

            using var resolver = builder.Build();
            var time = resolver.Resolve<Time<VContainerEditModeTimeChannels>>();
            var channels = resolver.Resolve<VContainerEditModeTimeChannels>();
            var tickables = resolver.Resolve<IReadOnlyList<ITickable>>();

            Assert.That(channels, Is.SameAs(time.Channels));
            Assert.That(channels.Gameplay.Scale, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(order, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(tickables.Count, Is.GreaterThanOrEqualTo(1));
            Assert.DoesNotThrow(() => tickables[0].Tick());
        }

        [Test]
        public void VContainerAdapter_MutatingRegistrationBuilderAfterResolve_Throws()
        {
            var builder = new ContainerBuilder();
            var reg = builder.RegisterTime<VContainerEditModeTimeChannels>();

            using var resolver = builder.Build();
            _ = resolver.Resolve<Time<VContainerEditModeTimeChannels>>();

            Assert.Throws<InvalidOperationException>(() => reg.Configure(_ => { }));
            Assert.Throws<InvalidOperationException>(() => reg.WithMaxDeltaTime(0.1f));
        }

        [TestCase(-0.1f)]
        [TestCase(float.NaN)]
        [TestCase(float.NegativeInfinity)]
        public void VContainerAdapter_InvalidMaxDeltaTime_Throws(float maxDeltaTime)
        {
            var builder = new ContainerBuilder();

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                builder.RegisterTime<VContainerEditModeTimeChannels>(maxDeltaTime)
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                builder.RegisterTime<VContainerEditModeTimeChannels>().WithMaxDeltaTime(maxDeltaTime)
            );
        }

        [Test]
        public void VContainerAdapter_NullArguments_Throw()
        {
            IContainerBuilder nullBuilder = null!;
            var builder = new ContainerBuilder();

            Assert.Throws<ArgumentNullException>(() => nullBuilder.RegisterTime<VContainerEditModeTimeChannels>());
            Assert.Throws<ArgumentNullException>(() =>
                builder.RegisterTime<VContainerEditModeTimeChannels>().Configure(null!)
            );
        }
    }
}
