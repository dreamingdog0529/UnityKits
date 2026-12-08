using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;

namespace UnityKits.Time.R3.Tests.EditMode
{
    [TimeChannels]
    public sealed partial class R3EditModeTimeChannels
    {
        public sealed partial class GameplayChannel
        {
            public sealed partial class HudChannel { }
        }
    }

    [TestFixture]
    public sealed class TimeR3EditModeTests
    {
        private const float Tolerance = 0.0001f;

        [Test]
        public void R3Adapter_ReplaysCurrentAndStopsAfterDispose()
        {
            var time = new Time<R3EditModeTimeChannels>();
            var observed = new List<float>();

            var subscription = time.Channels.Gameplay.Hud.ObserveEffectiveScale().Subscribe(v => observed.Add(v));
            time.Channels.Gameplay.Scale = 0.5f;
            subscription.Dispose();
            time.Channels.Gameplay.Scale = 2f;

            Assert.That(observed, Is.EqualTo(new[] { 1f, 0.5f }).Within(Tolerance));
        }

        [Test]
        public void R3Adapter_ReentrantChangeDuringReplay_IsDelivered()
        {
            var time = new Time<R3EditModeTimeChannels>();
            var observed = new List<float>();

            using var subscription = time
                .Channels.Gameplay.ObserveScale()
                .Subscribe(v =>
                {
                    observed.Add(v);
                    if (Math.Abs(v - 1f) < Tolerance)
                    {
                        time.Channels.Gameplay.Scale = 0.5f;
                    }
                });

            Assert.That(observed, Is.EqualTo(new[] { 1f, 0.5f }).Within(Tolerance));
        }
    }
}
