using System;
using NUnit.Framework;

namespace UnityKits.Time.Tests
{
    [TestFixture]
    public sealed class TimeAllocationTests
    {
        private const int WarmupIterations = 200;
        private const int MeasuredIterations = 1000;
        private const float FixedDeltaTime = 1f / 60f;

        [Test]
        public void TickAndStepFrameAndPropagation_DoNotAllocate()
        {
            var time = new Time<GeneratedChannels>();
            var observedFloat = 0f;
            var observedBool = false;
            time.Channels.Gameplay.Hud.EffectiveScaleChanged += v => observedFloat = v;
            time.Channels.Gameplay.Hud.IsEffectivelyPausedChanged += v => observedBool = v;
            time.IsGloballyPausedChanged += v => observedBool = v;

            for (var i = 0; i < WarmupIterations; i++)
            {
                time.Tick(FixedDeltaTime);
                time.StepFrame(FixedDeltaTime);
                time.Channels.Gameplay.Scale = i % 2 == 0 ? 0.5f : 1f;
                time.Channels.Gameplay.IsPaused = i % 2 == 0;
                time.PauseAll();
                time.ResumeAll();
            }

            var beforeTick = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < MeasuredIterations; i++)
            {
                time.Tick(FixedDeltaTime);
            }

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - beforeTick, Is.EqualTo(0));

            var beforeStep = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < MeasuredIterations; i++)
            {
                time.StepFrame(FixedDeltaTime);
            }

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - beforeStep, Is.EqualTo(0));

            var beforePropagate = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < MeasuredIterations; i++)
            {
                time.Channels.Gameplay.Scale = i % 2 == 0 ? 0.5f : 1f;
                time.Channels.Gameplay.IsPaused = i % 2 == 0;
                time.PauseAll();
                time.ResumeAll();
            }

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - beforePropagate, Is.EqualTo(0));
            Assert.That(observedFloat, Is.GreaterThanOrEqualTo(0f));
            Assert.That(observedBool, Is.False);
        }
    }
}
