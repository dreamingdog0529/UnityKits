using System;
using NUnit.Framework;

namespace UnityKits.Foundation.Time.Tests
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
            using var time = new Time<GeneratedChannels>();

            for (var i = 0; i < WarmupIterations; i++)
            {
                time.Tick(FixedDeltaTime);
                time.StepFrame(FixedDeltaTime);
                time.Channels.Gameplay.SetScale(i % 2 == 0 ? 0.5f : 1f);
                time.Channels.Gameplay.SetPaused(i % 2 == 0);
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
                time.Channels.Gameplay.SetScale(i % 2 == 0 ? 0.5f : 1f);
                time.Channels.Gameplay.SetPaused(i % 2 == 0);
                time.PauseAll();
                time.ResumeAll();
            }

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - beforePropagate, Is.EqualTo(0));
        }
    }
}
