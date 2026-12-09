using System;
using NUnit.Framework;

namespace UnityKits.Time.Tests
{
    [TestFixture]
    [Category("Allocation")]
    [NonParallelizable]
    public sealed class TimeAllocationTests
    {
        private const int WarmupIterations = 200;
        private const int MeasuredIterations = 1000;
        private const float FixedDeltaTime = 1f / 60f;

        [Test]
        public void Tick_DoesNotAllocate()
        {
            var time = new Time<GeneratedChannels>();

            for (var i = 0; i < WarmupIterations; i++)
            {
                time.Tick(FixedDeltaTime);
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < MeasuredIterations; i++)
            {
                time.Tick(FixedDeltaTime);
            }

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.EqualTo(0));
        }

        [Test]
        public void StepFrame_DoesNotAllocate()
        {
            var time = new Time<GeneratedChannels>();

            for (var i = 0; i < WarmupIterations; i++)
            {
                time.StepFrame(FixedDeltaTime);
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < MeasuredIterations; i++)
            {
                time.StepFrame(FixedDeltaTime);
            }

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.EqualTo(0));
        }

        [Test]
        public void PropagationAndResetAll_DoNotAllocate()
        {
            var time = new Time<GeneratedChannels>();
            var observedFloat = 0f;
            var observedBool = false;
            time.Channels.Gameplay.Hud.EffectiveScaleChanged += v => observedFloat = v;
            time.Channels.Gameplay.Hud.IsEffectivelyPausedChanged += v => observedBool = v;
            time.IsGloballyPausedChanged += v => observedBool = v;

            for (var i = 0; i < WarmupIterations; i++)
            {
                time.Channels.Gameplay.Scale = i % 2 == 0 ? 0.5f : 1f;
                time.Channels.Gameplay.IsPaused = true;
                time.Channels.Gameplay.IsPaused = false;
                time.PauseAll();
                time.ResumeAll();
                time.ResetAll();
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < MeasuredIterations; i++)
            {
                time.Channels.Gameplay.Scale = i % 2 == 0 ? 0.5f : 1f;
                time.Channels.Gameplay.IsPaused = true;
                time.Channels.Gameplay.IsPaused = false;
                time.PauseAll();
                time.ResumeAll();
                time.ResetAll();
            }

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.EqualTo(0));
            Assert.That(observedFloat, Is.GreaterThanOrEqualTo(0f));
            Assert.That(observedBool, Is.False);
        }

        [Test]
        public void Tick_WithPendingAndCompletedDelayWaiters_DoesNotAllocate()
        {
            var time = new Time<GeneratedChannels>();

            // ウォームアップ（初回スクラッチリスト等を確保済みにしておく）。
            var warmup1 = time.Channels.Gameplay.DelayAsync(0.1f);
            var warmup2 = time.Channels.Gameplay.DelayAsync(0.1f);
            time.Tick(0.2f);
            Assert.That(warmup1.IsCompletedSuccessfully && warmup2.IsCompletedSuccessfully, Is.True);

            // 待機者 0 件の定常 Tick がゼロアロケーションであること。
            var beforeIdle = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < MeasuredIterations; i++)
            {
                time.Tick(FixedDeltaTime);
            }

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - beforeIdle, Is.EqualTo(0));

            // 未完了待機者がいる間の Tick と同時完了 Tick がゼロアロケーションであること。
            var pending1 = time.Channels.Gameplay.DelayAsync(10f);
            var pending2 = time.Channels.Gameplay.DelayAsync(10f);

            var beforePending = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++)
            {
                time.Tick(0.01f);
            }

            time.Tick(10f);
            var allocatedDuringPendingAndComplete = GC.GetAllocatedBytesForCurrentThread() - beforePending;

            Assert.That(pending1.IsCompletedSuccessfully && pending2.IsCompletedSuccessfully, Is.True);
            Assert.That(allocatedDuringPendingAndComplete, Is.EqualTo(0));
        }
    }
}
