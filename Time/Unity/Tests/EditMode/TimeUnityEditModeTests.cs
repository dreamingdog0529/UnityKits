using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
#if UNITYKITS_TIME_R3
using R3;
#endif
#if UNITYKITS_TIME_VCONTAINER
using VContainer;
using VContainer.Unity;
#endif

namespace UnityKits.Time.Unity.Tests.EditMode
{
    [TimeChannels]
    public sealed partial class EditModeTimeChannels
    {
        public sealed partial class GameplayChannel
        {
            public sealed partial class HudChannel { }

            public sealed partial class WorldChannel { }
        }

        public sealed partial class CutsceneChannel { }
    }

    [TestFixture]
    public sealed class TimeUnityEditModeTests
    {
        private const float Tolerance = 0.0001f;

        [Test]
        public void SourceGenerator_GeneratesTimeChannelsAndTicksInUnity()
        {
            var time = new Time<EditModeTimeChannels>();

            time.Channels.Gameplay.Scale = 0.5f;
            time.Tick(1f);

            Assert.That(time.Channels.Gameplay.Hud.Path, Is.EqualTo("Gameplay.Hud"));
            Assert.That(time.Channels.Gameplay.Hud.Parent, Is.SameAs(time.Channels.Gameplay));
            Assert.That(time.Channels.Gameplay.Children.Count, Is.EqualTo(2));
            Assert.That(time.Channels.Gameplay.Hud.DeltaTime, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(time.Channels.Gameplay.Hud.ElapsedTime, Is.EqualTo(0.5d).Within(Tolerance));
        }

        [Test]
        public void AttachToPlayerLoop_InsertsAtUpdateHeadAndRemovesOnDispose()
        {
            var time = new Time<EditModeTimeChannels>();

            var handle = time.AttachToPlayerLoop();
            try
            {
                var loop = PlayerLoop.GetCurrentPlayerLoop();
                var updateSubSystems = FindUpdateSubSystems(loop);
                Assert.That(updateSubSystems, Is.Not.Null);
                Assert.That(updateSubSystems!.Length, Is.GreaterThan(0));
                Assert.That(updateSubSystems[0].type.Name, Is.EqualTo("TimePlayerLoopUpdate"));
            }
            finally
            {
                handle.Dispose();
                Assert.DoesNotThrow(() => handle.Dispose());
            }

            var loopAfterDispose = PlayerLoop.GetCurrentPlayerLoop();
            var updateAfterDispose = FindUpdateSubSystems(loopAfterDispose);
            Assert.That(updateAfterDispose, Is.Not.Null);
            for (var i = 0; i < updateAfterDispose!.Length; i++)
            {
                Assert.That(updateAfterDispose[i].type.Name, Is.Not.EqualTo("TimePlayerLoopUpdate"));
            }
        }

        [TestCase(-0.1f)]
        [TestCase(float.NaN)]
        [TestCase(float.NegativeInfinity)]
        public void AttachToPlayerLoop_InvalidMaxDeltaTime_Throws(float maxDeltaTime)
        {
            var time = new Time<EditModeTimeChannels>();

            Assert.Throws<ArgumentOutOfRangeException>(() => time.AttachToPlayerLoop(maxDeltaTime));
        }

#if UNITYKITS_TIME_R3
        [Test]
        public void R3Adapter_ReplaysCurrentAndStopsAfterDispose()
        {
            var time = new Time<EditModeTimeChannels>();
            var observed = new List<float>();

            var subscription = time.Channels.Gameplay.Hud.ObserveEffectiveScale().Subscribe(v => observed.Add(v));
            time.Channels.Gameplay.Scale = 0.5f;
            subscription.Dispose();
            time.Channels.Gameplay.Scale = 2f;

            Assert.That(observed, Is.EqualTo(new[] { 1f, 0.5f }).Within(Tolerance));
        }
#endif

#if UNITYKITS_TIME_VCONTAINER
        [Test]
        public void VContainerAdapter_RegistersTimeAndChannelsAsSingletons()
        {
            var builder = new ContainerBuilder();
            builder
                .RegisterTime<EditModeTimeChannels>()
                .WithMaxDeltaTime(0.05f)
                .Configure(t => t.Channels.Gameplay.SetScale(0.5f));

            using var resolver = builder.Build();
            var time = resolver.Resolve<Time<EditModeTimeChannels>>();
            var channels = resolver.Resolve<EditModeTimeChannels>();
            var tickables = resolver.Resolve<IReadOnlyList<ITickable>>();

            Assert.That(channels, Is.SameAs(time.Channels));
            Assert.That(channels.Gameplay.Scale, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(tickables.Count, Is.GreaterThanOrEqualTo(1));
        }

        [TestCase(-0.1f)]
        [TestCase(float.NaN)]
        [TestCase(float.NegativeInfinity)]
        public void VContainerAdapter_InvalidMaxDeltaTime_Throws(float maxDeltaTime)
        {
            var builder = new ContainerBuilder();

            Assert.Throws<ArgumentOutOfRangeException>(() => builder.RegisterTime<EditModeTimeChannels>(maxDeltaTime));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                builder.RegisterTime<EditModeTimeChannels>().WithMaxDeltaTime(maxDeltaTime)
            );
        }

        [Test]
        public void VContainerAdapter_NullConfigure_Throws()
        {
            var builder = new ContainerBuilder();

            Assert.Throws<ArgumentNullException>(() => builder.RegisterTime<EditModeTimeChannels>().Configure(null!));
        }
#endif

        private static PlayerLoopSystem[]? FindUpdateSubSystems(PlayerLoopSystem root)
        {
            var subSystems = root.subSystemList;
            if (subSystems is null)
            {
                return null;
            }

            for (var i = 0; i < subSystems.Length; i++)
            {
                if (subSystems[i].type == typeof(Update))
                {
                    return subSystems[i].subSystemList;
                }
            }

            return null;
        }
    }
}
