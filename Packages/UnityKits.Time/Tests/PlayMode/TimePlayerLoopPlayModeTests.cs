using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
#if UNITYKITS_TIME_VCONTAINER
using VContainer;
#endif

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
        private const int MaxWaitFrames = 10;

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
                while (probe.UpdateCount == 0 && waited < MaxWaitFrames)
                {
                    waited++;
                    yield return null;
                }

                Assert.That(probe.UpdateCount, Is.GreaterThanOrEqualTo(1));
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

        [UnityTest]
        public IEnumerator AttachToPlayerLoop_ClampsDeltaTimeToMaxDeltaTime()
        {
            const float maxDelta = 0.0001f;
            var time = new Time<PlayModeTimeChannels>();
            using var handle = time.AttachToPlayerLoop(maxDelta);

            yield return null;
            yield return null;

            Assert.That(time.Channels.Gameplay.DeltaTime, Is.LessThanOrEqualTo(maxDelta + Tolerance));
        }

#if UNITYKITS_TIME_VCONTAINER
        [UnityTest]
        public IEnumerator RegisterTime_TicksChannelsInPlayMode()
        {
            var builder = new ContainerBuilder();
            builder.RegisterTime<PlayModeTimeChannels>();

            using var resolver = builder.Build();
            var channels = resolver.Resolve<PlayModeTimeChannels>();

            var waited = 0;
            while (channels.Gameplay.ElapsedTime <= 0d && waited < MaxWaitFrames)
            {
                waited++;
                yield return null;
            }

            Assert.That(channels.Gameplay.ElapsedTime, Is.GreaterThan(0d));
        }
#endif

        private sealed class UpdateOrderProbe : MonoBehaviour
        {
            private Time<PlayModeTimeChannels>? _time;

            public int UpdateCount { get; private set; }

            public float FirstUpdateDelta { get; private set; }

            public double FirstUpdateElapsed { get; private set; }

            public float FirstUpdateUnscaledDelta { get; private set; }

            public void Initialize(Time<PlayModeTimeChannels> time)
            {
                _time = time;
            }

            private void Update()
            {
                if (_time is null)
                {
                    return;
                }

                if (UpdateCount == 0)
                {
                    FirstUpdateDelta = _time.Channels.Gameplay.DeltaTime;
                    FirstUpdateElapsed = _time.Channels.Gameplay.ElapsedTime;
                    FirstUpdateUnscaledDelta = UnityEngine.Time.unscaledDeltaTime;
                }

                UpdateCount++;
            }
        }
    }
}
