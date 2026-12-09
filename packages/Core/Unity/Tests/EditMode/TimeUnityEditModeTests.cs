using System;
using NUnit.Framework;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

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

            Assert.That(ContainsTimePlayerLoopUpdate(PlayerLoop.GetCurrentPlayerLoop()), Is.False);
        }

        [Test]
        public void AttachToPlayerLoop_MultipleInstances_KeepsLoopUntilLastDisposed()
        {
            var time1 = new Time<EditModeTimeChannels>();
            var time2 = new Time<EditModeTimeChannels>();

            var handle1 = time1.AttachToPlayerLoop();
            IDisposable? handle2 = null;
            try
            {
                handle2 = time2.AttachToPlayerLoop();
                Assert.That(ContainsTimePlayerLoopUpdate(PlayerLoop.GetCurrentPlayerLoop()), Is.True);

                handle1.Dispose();
                Assert.That(ContainsTimePlayerLoopUpdate(PlayerLoop.GetCurrentPlayerLoop()), Is.True);
            }
            finally
            {
                handle2?.Dispose();
                handle1.Dispose();
            }

            Assert.That(ContainsTimePlayerLoopUpdate(PlayerLoop.GetCurrentPlayerLoop()), Is.False);
        }

        [Test]
        public void AttachToPlayerLoop_DuplicateInstance_ThrowsInvalidOperationException()
        {
            var time = new Time<EditModeTimeChannels>();

            using var handle = time.AttachToPlayerLoop();
            Assert.Throws<InvalidOperationException>(() => time.AttachToPlayerLoop());
        }

        [Test]
        public void AttachToPlayerLoop_NullTime_ThrowsArgumentNullException()
        {
            Time<EditModeTimeChannels> nullTime = null!;
            Assert.Throws<ArgumentNullException>(() => nullTime.AttachToPlayerLoop());
        }

        [Test]
        public void AttachToPlayerLoop_ZeroMaxDeltaTime_IsAccepted()
        {
            var time = new Time<EditModeTimeChannels>();
            using var handle = time.AttachToPlayerLoop(0f);
            Assert.That(ContainsTimePlayerLoopUpdate(PlayerLoop.GetCurrentPlayerLoop()), Is.True);
        }

        [TestCase(-0.1f)]
        [TestCase(float.NaN)]
        [TestCase(float.NegativeInfinity)]
        public void AttachToPlayerLoop_InvalidMaxDeltaTime_Throws(float maxDeltaTime)
        {
            var time = new Time<EditModeTimeChannels>();

            Assert.Throws<ArgumentOutOfRangeException>(() => time.AttachToPlayerLoop(maxDeltaTime));
        }

        private static bool ContainsTimePlayerLoopUpdate(PlayerLoopSystem root)
        {
            var updateSubSystems = FindUpdateSubSystems(root);
            if (updateSubSystems is null)
            {
                return false;
            }

            for (var i = 0; i < updateSubSystems.Length; i++)
            {
                if (updateSubSystems[i].type.Name == "TimePlayerLoopUpdate")
                {
                    return true;
                }
            }

            return false;
        }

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
