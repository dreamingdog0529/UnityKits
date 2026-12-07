using System.Collections.Generic;
using LitMotion;
using NUnit.Framework;

namespace UnityKits.LitMotionExtensions.Tests
{
    public class LoopSpecTests
    {
        [SetUp]
        public void SetUp()
        {
            ManualMotionDispatcher.Default.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            ManualMotionDispatcher.Default.Reset();
        }

        private static void Update(double deltaTime)
        {
            ManualMotionDispatcher.Default.Update(deltaTime);
        }

        [Test]
        public void RestartLoopsReplayFromStart()
        {
            var values = new List<float>();
            int completed = 0;
            MotionHandle handle = LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithLoops(2, LoopType.Restart)
                .WithOnComplete(() => completed++)
                .Bind(values, (v, s) => s.Add(v));

            Update(0.5);
            Update(0.5);
            Update(0.5);
            Assert.That(handle.IsActive(), Is.True);
            Update(0.5);

            Assert.That(values, Is.EqualTo(new[] { 0f, 5f, 0f, 5f, 10f }));
            Assert.That(completed, Is.EqualTo(1));
            Assert.That(handle.IsActive(), Is.False);
        }

        [Test]
        public void YoyoWithEvenLoopsEndsAtStart()
        {
            var values = new List<float>();
            int completed = 0;
            LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithLoops(2, LoopType.Yoyo)
                .WithOnComplete(() => completed++)
                .Bind(values, (v, s) => s.Add(v));

            Update(0.5);
            Update(0.5);
            Update(0.5);
            Update(0.5);

            Assert.That(values, Is.EqualTo(new[] { 0f, 5f, 10f, 5f, 0f }));
            Assert.That(completed, Is.EqualTo(1));
        }

        [Test]
        public void YoyoWithOddLoopsEndsAtTarget()
        {
            var values = new List<float>();
            LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithLoops(3, LoopType.Yoyo)
                .Bind(values, (v, s) => s.Add(v));

            for (int i = 0; i < 6; i++)
            {
                Update(0.5);
            }

            Assert.That(values[values.Count - 1], Is.EqualTo(10f));
        }

        [Test]
        public void InfiniteLoopsNeverCompleteAndCancelEndsIt()
        {
            var values = new List<float>();
            int completed = 0;
            int cancelled = 0;
            MotionHandle handle = LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithLoops(-1)
                .WithOnComplete(() => completed++)
                .WithOnCancel(() => cancelled++)
                .Bind(values, (v, s) => s.Add(v));

            for (int i = 0; i < 10; i++)
            {
                Update(1.0);
            }
            Assert.That(handle.IsActive(), Is.True);
            Assert.That(completed, Is.EqualTo(0));

            handle.Cancel();

            Assert.That(handle.IsActive(), Is.False);
            Assert.That(completed, Is.EqualTo(0));
            Assert.That(cancelled, Is.EqualTo(1));
        }
    }
}
