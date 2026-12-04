using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;

namespace UnityKits.Time.R3.Tests
{
    [TimeChannels]
    public sealed partial class R3TestChannels
    {
        public sealed partial class GameplayChannel
        {
            public sealed partial class HudChannel { }
        }
    }

    [TestFixture]
    public sealed class TimeR3ExtensionsTests
    {
        private const float Tolerance = 0.0001f;
        private static readonly float[] _expectedScaleReplay = [0.5f, 2f];
        private static readonly float[] _expectedQuarter = [0.25f];
        private static readonly float[] _expectedEffectiveScaleSequence = [1f, 0.5f, 0.4f, 0f, 0.4f];
        private static readonly bool[] _expectedPauseCycle = [false, true, false];
        private static readonly bool[] _expectedEffectivePauseCycle = [false, true, false, true, false];
        private static readonly float[] _expectedHalf = [0.5f];
        private static readonly bool[] _expectedSingleTrue = [true];
        private static readonly float[] _expectedHalfThenQuarter = [0.5f, 0.25f];
        private static readonly float[] _expectedOne = [1f];

        [Test]
        public void R3AssemblyExposesOnlyTimeR3Extensions()
        {
            var exportedTypes = typeof(TimeR3Extensions).Assembly.GetExportedTypes();

            Assert.That(exportedTypes, Is.EquivalentTo(new[] { typeof(TimeR3Extensions) }));
        }

        [Test]
        public void ObserveScale_ReplaysCurrentByDefault_AndNotifiesChanges()
        {
            var time = new Time<R3TestChannels>();
            time.Channels.Gameplay.Scale = 0.5f;

            var received = new List<float>();
            using var subscription = time.Channels.Gameplay.ObserveScale().Subscribe(received.Add);

            time.Channels.Gameplay.Scale = 2f;

            Assert.That(received, Is.EqualTo(_expectedScaleReplay).Within(Tolerance));
        }

        [Test]
        public void ObserveScale_ReplayCurrentFalse_SkipsInitialValue()
        {
            var time = new Time<R3TestChannels>();
            var received = new List<float>();
            using var subscription = time.Channels.Gameplay.ObserveScale(replayCurrent: false).Subscribe(received.Add);

            Assert.That(received, Is.Empty);

            time.Channels.Gameplay.Scale = 0.25f;
            Assert.That(received, Is.EqualTo(_expectedQuarter).Within(Tolerance));
        }

        [Test]
        public void ObserveEffectiveScale_ReplaysAndPropagatesParentChangesAndPause()
        {
            var time = new Time<R3TestChannels>();
            var received = new List<float>();
            using var subscription = time.Channels.Gameplay.Hud.ObserveEffectiveScale().Subscribe(received.Add);

            time.Channels.Gameplay.Scale = 0.5f;
            time.Channels.Gameplay.Hud.Scale = 0.8f;
            time.Channels.Gameplay.Pause();
            time.Channels.Gameplay.Resume();

            Assert.That(received, Is.EqualTo(_expectedEffectiveScaleSequence).Within(Tolerance));
        }

        [Test]
        public void ObserveIsPaused_ReplaysAndNotifies()
        {
            var time = new Time<R3TestChannels>();
            var received = new List<bool>();
            using var subscription = time.Channels.Gameplay.ObserveIsPaused().Subscribe(received.Add);

            time.Channels.Gameplay.Pause();
            time.Channels.Gameplay.Resume();

            Assert.That(received, Is.EqualTo(_expectedPauseCycle));
        }

        [Test]
        public void ObserveIsEffectivelyPaused_ReplaysAndPropagatesGlobalAndParentPause()
        {
            var time = new Time<R3TestChannels>();
            var received = new List<bool>();
            using var subscription = time.Channels.Gameplay.Hud.ObserveIsEffectivelyPaused().Subscribe(received.Add);

            time.PauseAll();
            time.ResumeAll();
            time.Channels.Gameplay.Pause();
            time.Channels.Gameplay.Resume();

            Assert.That(received, Is.EqualTo(_expectedEffectivePauseCycle));
        }

        [Test]
        public void ObserveIsGloballyPaused_ReplaysAndNotifies()
        {
            var time = new Time<R3TestChannels>();
            var received = new List<bool>();
            using var subscription = time.ObserveIsGloballyPaused().Subscribe(received.Add);

            time.PauseAll();
            time.ResumeAll();

            Assert.That(received, Is.EqualTo(_expectedPauseCycle));
        }

        [Test]
        public void Subscription_DisposeStopsNotificationsAndIsIdempotent()
        {
            var time = new Time<R3TestChannels>();
            var scaleValues = new List<float>();
            var globalValues = new List<bool>();

            var scaleSub = time.Channels.Gameplay.ObserveScale(replayCurrent: false).Subscribe(scaleValues.Add);
            var globalSub = time.ObserveIsGloballyPaused(replayCurrent: false).Subscribe(globalValues.Add);

            time.Channels.Gameplay.Scale = 0.5f;
            time.PauseAll();

            scaleSub.Dispose();
            scaleSub.Dispose();
            globalSub.Dispose();
            globalSub.Dispose();

            time.Channels.Gameplay.Scale = 2f;
            time.ResumeAll();

            Assert.That(scaleValues, Is.EqualTo(_expectedHalf).Within(Tolerance));
            Assert.That(globalValues, Is.EqualTo(_expectedSingleTrue));
        }

        [Test]
        public void MultipleSubscribers_DisposingOneKeepsOtherActive()
        {
            var time = new Time<R3TestChannels>();
            var first = new List<float>();
            var second = new List<float>();

            var sub1 = time.Channels.Gameplay.ObserveScale(replayCurrent: false).Subscribe(first.Add);
            using var sub2 = time.Channels.Gameplay.ObserveScale(replayCurrent: false).Subscribe(second.Add);

            time.Channels.Gameplay.Scale = 0.5f;
            sub1.Dispose();
            time.Channels.Gameplay.Scale = 0.25f;

            Assert.That(first, Is.EqualTo(_expectedHalf).Within(Tolerance));
            Assert.That(second, Is.EqualTo(_expectedHalfThenQuarter).Within(Tolerance));
        }

        [Test]
        public void ObserveWithTakeOne_ReceivesReplayedValueAndUnsubscribes()
        {
            var time = new Time<R3TestChannels>();
            var received = new List<float>();

            using var subscription = time.Channels.Gameplay.ObserveScale().Take(1).Subscribe(received.Add);
            time.Channels.Gameplay.Scale = 0.5f;

            Assert.That(received, Is.EqualTo(_expectedOne).Within(Tolerance));
        }

        [Test]
        public void NullArguments_ThrowArgumentNullException()
        {
            TimeChannel nullChannel = null!;
            Time<R3TestChannels> nullTime = null!;

            Assert.Throws<ArgumentNullException>(() => nullChannel.ObserveScale());
            Assert.Throws<ArgumentNullException>(() => nullChannel.ObserveEffectiveScale());
            Assert.Throws<ArgumentNullException>(() => nullChannel.ObserveIsPaused());
            Assert.Throws<ArgumentNullException>(() => nullChannel.ObserveIsEffectivelyPaused());
            Assert.Throws<ArgumentNullException>(() => nullTime.ObserveIsGloballyPaused());
        }
    }
}
