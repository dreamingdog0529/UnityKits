using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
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
        private static readonly float[] _expectedOneThenTwo = [1f, 2f];
        private static readonly float[] _expectedTwoThenHalf = [2f, 0.5f];
        private static readonly bool[] _expectedFalseThenTrue = [false, true];
        private static readonly bool[] _expectedTrueThenFalse = [true, false];
        private static readonly float[] _expectedHalfThenZero = [0.5f, 0f];

        [Test]
        public void R3AssemblyExposesOnlyTimeR3Extensions()
        {
            var exportedTypes = typeof(TimeR3Extensions)
                .Assembly.GetExportedTypes()
                .Where(t => t.Namespace == "UnityKits.Time")
                .ToArray();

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

            var weakSentinel = SubscribeTakeOneAndDrop(time.Channels.Gameplay, received);
            time.Channels.Gameplay.Scale = 0.5f;

            ForceGc();

            Assert.That(received, Is.EqualTo(_expectedOne).Within(Tolerance));
            Assert.That(weakSentinel.IsAlive, Is.False);
            GC.KeepAlive(time);
        }

        [Test]
        public void Dispose_ReleasesObserverForGarbageCollection()
        {
            var time = new Time<R3TestChannels>();

            var weakSentinel = SubscribeDisposeAndDrop(time.Channels.Gameplay);
            ForceGc();

            Assert.That(weakSentinel.IsAlive, Is.False);
            GC.KeepAlive(time);
        }

        [Test]
        public void ReplayCurrent_ReentrantMutationDuringInitialOnNext_IsNotDropped()
        {
            var time = new Time<R3TestChannels>();

            var scaleReceived = new List<float>();
            using (
                time
                    .Channels.Gameplay.ObserveScale()
                    .Subscribe(v =>
                    {
                        scaleReceived.Add(v);
                        if (Math.Abs(v - 1f) < Tolerance)
                        {
                            time.Channels.Gameplay.Scale = 2f;
                        }
                    })
            )
            {
                Assert.That(scaleReceived, Is.EqualTo(_expectedOneThenTwo).Within(Tolerance));
            }

            var effectiveScaleReceived = new List<float>();
            using (
                time
                    .Channels.Gameplay.Hud.ObserveEffectiveScale()
                    .Subscribe(v =>
                    {
                        effectiveScaleReceived.Add(v);
                        if (Math.Abs(v - 2f) < Tolerance)
                        {
                            time.Channels.Gameplay.Scale = 0.5f;
                        }
                    })
            )
            {
                Assert.That(effectiveScaleReceived, Is.EqualTo(_expectedTwoThenHalf).Within(Tolerance));
            }

            var pausedReceived = new List<bool>();
            using (
                time
                    .Channels.Gameplay.ObserveIsPaused()
                    .Subscribe(v =>
                    {
                        pausedReceived.Add(v);
                        if (!v)
                        {
                            time.Channels.Gameplay.Pause();
                        }
                    })
            )
            {
                Assert.That(pausedReceived, Is.EqualTo(_expectedFalseThenTrue));
            }

            var effectivePausedReceived = new List<bool>();
            using (
                time
                    .Channels.Gameplay.Hud.ObserveIsEffectivelyPaused()
                    .Subscribe(v =>
                    {
                        effectivePausedReceived.Add(v);
                        if (v)
                        {
                            time.Channels.Gameplay.Resume();
                        }
                    })
            )
            {
                Assert.That(effectivePausedReceived, Is.EqualTo(_expectedTrueThenFalse));
            }

            var globalPausedReceived = new List<bool>();
            using (
                time.ObserveIsGloballyPaused()
                    .Subscribe(v =>
                    {
                        globalPausedReceived.Add(v);
                        if (!v)
                        {
                            time.PauseAll();
                        }
                    })
            )
            {
                Assert.That(globalPausedReceived, Is.EqualTo(_expectedFalseThenTrue));
            }
        }

        [Test]
        public void AllObservables_ReplayCurrentFalse_AndDisposeStopNotifications()
        {
            var time = new Time<R3TestChannels>();
            var effScale = new List<float>();
            var isPaused = new List<bool>();
            var effPaused = new List<bool>();

            var sub1 = time.Channels.Gameplay.Hud.ObserveEffectiveScale(replayCurrent: false).Subscribe(effScale.Add);
            var sub2 = time.Channels.Gameplay.ObserveIsPaused(replayCurrent: false).Subscribe(isPaused.Add);
            var sub3 = time
                .Channels.Gameplay.Hud.ObserveIsEffectivelyPaused(replayCurrent: false)
                .Subscribe(effPaused.Add);

            Assert.That(effScale, Is.Empty);
            Assert.That(isPaused, Is.Empty);
            Assert.That(effPaused, Is.Empty);

            time.Channels.Gameplay.Scale = 0.5f;
            time.Channels.Gameplay.Pause();

            sub1.Dispose();
            sub2.Dispose();
            sub3.Dispose();

            time.Channels.Gameplay.Scale = 2f;
            time.Channels.Gameplay.Resume();

            Assert.That(effScale, Is.EqualTo(_expectedHalfThenZero).Within(Tolerance));
            Assert.That(isPaused, Is.EqualTo(_expectedSingleTrue));
            Assert.That(effPaused, Is.EqualTo(_expectedSingleTrue));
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

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference SubscribeTakeOneAndDrop(TimeChannel channel, List<float> received)
        {
            var sentinel = new object();
            var subscription = channel
                .ObserveScale()
                .Take(1)
                .Subscribe(v =>
                {
                    GC.KeepAlive(sentinel);
                    received.Add(v);
                });
            subscription.Dispose();
            return new WeakReference(sentinel);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference SubscribeDisposeAndDrop(TimeChannel channel)
        {
            var sentinel = new object();
            var subscription = channel.ObserveScale(replayCurrent: false).Subscribe(_ => GC.KeepAlive(sentinel));
            subscription.Dispose();
            return new WeakReference(sentinel);
        }

        private static void ForceGc()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }
}
