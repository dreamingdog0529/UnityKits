using System;
using System.Collections.Generic;
using LitMotion;
using NUnit.Framework;

namespace UnityKits.LitMotionExtensions.Tests
{
    public class LifecycleSpecTests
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
        public void MotionProgressesAndCompletes()
        {
            var values = new List<float>();
            int completed = 0;
            MotionHandle handle = LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithOnComplete(() => completed++)
                .Bind(values, (v, s) => s.Add(v));

            Update(0.25);
            Update(0.25);
            Update(0.25);
            Assert.That(handle.IsActive(), Is.True);
            Update(0.25);

            Assert.That(values, Is.EqualTo(new[] { 0f, 2.5f, 5f, 7.5f, 10f }));
            Assert.That(completed, Is.EqualTo(1));
            Assert.That(handle.IsActive(), Is.False);
        }

        [Test]
        public void DelaySuppressesUpdatesThenPlays()
        {
            var values = new List<float>();
            LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithDelay(0.5f)
                .Bind(values, (v, s) => s.Add(v));

            Update(0.25);
            Update(0.25);
            Assert.That(values, Is.All.EqualTo(0f));

            Update(0.25);
            Assert.That(values[values.Count - 1], Is.EqualTo(2.5f));
        }

        [Test]
        public void ZeroDurationCompletesOnFirstUpdate()
        {
            var values = new List<float>();
            int completed = 0;
            MotionHandle handle = LMotion
                .Create(0f, 10f, 0f)
                .WithScheduler(MotionScheduler.Manual)
                .WithOnComplete(() => completed++)
                .Bind(values, (v, s) => s.Add(v));

            Update(0.25);

            Assert.That(values, Is.EqualTo(new[] { 0f, 10f }));
            Assert.That(completed, Is.EqualTo(1));
            Assert.That(handle.IsActive(), Is.False);
        }

        [Test]
        public void CancelStopsMotionAndFiresOnCancelOnce()
        {
            var values = new List<float>();
            int cancelled = 0;
            int completed = 0;
            MotionHandle handle = LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithOnCancel(() => cancelled++)
                .WithOnComplete(() => completed++)
                .Bind(values, (v, s) => s.Add(v));

            Update(0.25);
            handle.Cancel();
            Assert.That(handle.TryCancel(), Is.False);
            Update(0.25);

            Assert.That(values, Is.EqualTo(new[] { 0f, 2.5f }));
            Assert.That(cancelled, Is.EqualTo(1));
            Assert.That(completed, Is.EqualTo(0));
            Assert.That(handle.IsActive(), Is.False);
        }

        [Test]
        public void StaleHandleDoesNotAffectNewMotion()
        {
            var firstValues = new List<float>();
            MotionHandle stale = LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .Bind(firstValues, (v, s) => s.Add(v));
            stale.Cancel();

            var secondValues = new List<float>();
            MotionHandle live = LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .Bind(secondValues, (v, s) => s.Add(v));

            Assert.That(stale.IsActive(), Is.False);
            Assert.That(stale.TryCancel(), Is.False);
            Assert.That(stale.TryComplete(), Is.False);
            Assert.That(live.IsActive(), Is.True);

            Update(0.25);
            Assert.That(secondValues, Is.EqualTo(new[] { 0f, 2.5f }));
        }

        [Test]
        public void CompleteDuringDelayFinishesAtEndValue()
        {
            var values = new List<float>();
            int completed = 0;
            MotionHandle handle = LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithDelay(0.5f)
                .WithOnComplete(() => completed++)
                .Bind(values, (v, s) => s.Add(v));

            handle.Complete();

            Assert.That(values, Is.EqualTo(new[] { 0f, 10f }));
            Assert.That(completed, Is.EqualTo(1));
            Assert.That(handle.IsActive(), Is.False);
        }

        [Test]
        public void EaseShapesValues()
        {
            var values = new List<float>();
            LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithEase(Ease.OutQuad)
                .Bind(values, (v, s) => s.Add(v));

            Update(0.5);
            Assert.That(values, Is.EqualTo(new[] { 0f, 7.5f }));
        }

        [Test]
        public void UpdateAfterWarmupAllocatesNothing()
        {
            float sink = 0f;
            MotionHandle handle = LMotion
                .Create(0f, 10f, 1f)
                .WithScheduler(MotionScheduler.Manual)
                .WithLoops(-1)
                .Bind(x => sink = x);
            Update(0.1);

            long before = GC.GetAllocatedBytesForCurrentThread();
            Update(0.1);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.EqualTo(0));
            Assert.That(sink, Is.GreaterThan(0f));
            handle.Cancel();
        }
    }
}
