using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Time.Unity.Tests.PlayMode
{
    [TimeChannels]
    public sealed partial class PlayModeTimeChannels
    {
        public sealed partial class GameplayChannel
        {
            public sealed partial class HudChannel { }
        }
    }

    [TestFixture]
    public sealed class TimePlayerLoopPlayModeTests
    {
        private const float Tolerance = 0.0001f;
        private const int MaxWaitFrames = 15;

        [UnityTest]
        public IEnumerator AttachToPlayerLoop_TicksBeforeMonoBehaviourUpdate()
        {
            var time = new Time<PlayModeTimeChannels>();
            var host = new GameObject("TimeUpdateOrderProbe");
            var probe = host.AddComponent<UpdateOrderProbe>();
            probe.Initialize(time);

            using var handle = time.AttachToPlayerLoop();
            try
            {
                var waited = 0;
                while (!probe.CapturedNonZeroFrame && waited < MaxWaitFrames)
                {
                    waited++;
                    yield return null;
                }

                Assert.That(probe.CapturedNonZeroFrame, Is.True);
                Assert.That(probe.FirstUpdateElapsed, Is.GreaterThan(0d));
                Assert.That(probe.FirstUpdateDelta, Is.EqualTo(probe.FirstUpdateUnscaledDelta).Within(Tolerance));
            }
            finally
            {
                UnityEngine.Object.Destroy(host);
            }
        }

        [UnityTest]
        public IEnumerator AttachToPlayerLoop_DisposeStopsFurtherTicks()
        {
            var time = new Time<PlayModeTimeChannels>();
            var handle = time.AttachToPlayerLoop();
            try
            {
                var waited = 0;
                while (time.Channels.Gameplay.ElapsedTime <= 0d && waited < MaxWaitFrames)
                {
                    waited++;
                    yield return null;
                }

                Assert.That(time.Channels.Gameplay.ElapsedTime, Is.GreaterThan(0d));

                handle.Dispose();
                Assert.DoesNotThrow(() => handle.Dispose());

                var elapsedAtDispose = time.Channels.Gameplay.ElapsedTime;
                yield return null;
                yield return null;

                Assert.That(time.Channels.Gameplay.ElapsedTime, Is.EqualTo(elapsedAtDispose));
            }
            finally
            {
                handle.Dispose();
            }
        }

        [UnityTest]
        public IEnumerator AttachToPlayerLoop_ClampsDeltaTimeToMaxDeltaTime()
        {
            const float maxDelta = 0.0001f;
            var time = new Time<PlayModeTimeChannels>();
            using var handle = time.AttachToPlayerLoop(maxDelta);

            var waited = 0;
            while (time.Channels.Gameplay.ElapsedTime <= 0d && waited < MaxWaitFrames)
            {
                waited++;
                yield return null;
            }

            Assert.That(time.Channels.Gameplay.ElapsedTime, Is.GreaterThan(0d));
            Assert.That(time.Channels.Gameplay.DeltaTime, Is.GreaterThan(0f));
            Assert.That(time.Channels.Gameplay.DeltaTime, Is.LessThanOrEqualTo(maxDelta + 1e-6f));
        }

        [UnityTest]
        public IEnumerator AttachToPlayerLoop_MultipleInstances_DisposingOneKeepsOtherTicking()
        {
            var time1 = new Time<PlayModeTimeChannels>();
            var time2 = new Time<PlayModeTimeChannels>();

            var handle1 = time1.AttachToPlayerLoop();
            var handle2 = time2.AttachToPlayerLoop();
            try
            {
                var waited = 0;
                while (
                    (time1.Channels.Gameplay.ElapsedTime <= 0d || time2.Channels.Gameplay.ElapsedTime <= 0d)
                    && waited < MaxWaitFrames
                )
                {
                    waited++;
                    yield return null;
                }

                Assert.That(time1.Channels.Gameplay.ElapsedTime, Is.GreaterThan(0d));
                Assert.That(time2.Channels.Gameplay.ElapsedTime, Is.GreaterThan(0d));

                handle1.Dispose();
                var t1Frozen = time1.Channels.Gameplay.ElapsedTime;
                var t2Before = time2.Channels.Gameplay.ElapsedTime;

                waited = 0;
                while (time2.Channels.Gameplay.ElapsedTime <= t2Before && waited < MaxWaitFrames)
                {
                    waited++;
                    yield return null;
                }

                Assert.That(time1.Channels.Gameplay.ElapsedTime, Is.EqualTo(t1Frozen));
                Assert.That(time2.Channels.Gameplay.ElapsedTime, Is.GreaterThan(t2Before));
            }
            finally
            {
                handle1.Dispose();
                handle2.Dispose();
            }
        }

        private sealed class UpdateOrderProbe : MonoBehaviour
        {
            private Time<PlayModeTimeChannels>? _time;

            public bool CapturedNonZeroFrame { get; private set; }

            public float FirstUpdateDelta { get; private set; }

            public double FirstUpdateElapsed { get; private set; }

            public float FirstUpdateUnscaledDelta { get; private set; }

            public void Initialize(Time<PlayModeTimeChannels> time)
            {
                _time = time;
            }

            private void Update()
            {
                if (_time is null || CapturedNonZeroFrame)
                {
                    return;
                }

                var unscaled = UnityEngine.Time.unscaledDeltaTime;
                if (unscaled > 0f)
                {
                    FirstUpdateDelta = _time.Channels.Gameplay.DeltaTime;
                    FirstUpdateElapsed = _time.Channels.Gameplay.ElapsedTime;
                    FirstUpdateUnscaledDelta = unscaled;
                    CapturedNonZeroFrame = true;
                }
            }
        }
    }
}
