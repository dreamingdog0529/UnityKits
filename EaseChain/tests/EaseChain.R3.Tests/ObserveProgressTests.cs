using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;

namespace UnityKits.EaseChain.Tests
{
    [TestFixture]
    public class ObserveProgressTests
    {
        private static readonly float[] _expected3 = new[] { 0.25f, 1f };
        private static readonly float[] _expected2 = new[] { 0.25f };
        private static readonly float[] _expected = new[] { 0.25f, 0.5f, 0.75f, 1f };

        private sealed class TestObserver : Observer<float>
        {
            public readonly List<float> Values = new List<float>();
            public Result? Completion;
            public Exception? Error;

            protected override void OnNextCore(float value)
            {
                Values.Add(value);
            }

            protected override void OnErrorResumeCore(Exception error)
            {
                Error = error;
            }

            protected override void OnCompletedCore(Result result)
            {
                Completion = result;
            }
        }

        [SetUp]
        public void SetUp()
        {
            TweenEngine.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            TweenEngine.Clear();
        }

        private static TweenHandle StartTween()
        {
            var values = new List<float>();
            return Tween.Create(0f, 10f, 1f).Start(values, (v, s) => s.Add(v));
        }

        [Test]
        public void EmitsProgressInOrderAndCompletesWithFinalValue()
        {
            TweenHandle handle = StartTween();
            var observer = new TestObserver();
            using (handle.ObserveProgress().Subscribe(observer))
            {
                TweenDriver.Tick(0.25f, 0f);
                TweenDriver.Tick(0.25f, 0f);
                TweenDriver.Tick(0.25f, 0f);
                Assert.That(observer.Completion, Is.Null);
                TweenDriver.Tick(0.25f, 0f);
            }

            Assert.That(observer.Values, Is.EqualTo(_expected));
            Assert.That(observer.Completion, Is.EqualTo(Result.Success));
            Assert.That(observer.Error, Is.Null);
        }

        [Test]
        public void CancellingTweenCompletesStreamWithoutError()
        {
            TweenHandle handle = StartTween();
            var observer = new TestObserver();
            using (handle.ObserveProgress().Subscribe(observer))
            {
                TweenDriver.Tick(0.25f, 0f);
                handle.Cancel();
            }

            Assert.That(observer.Values, Is.EqualTo(_expected2));
            Assert.That(observer.Completion, Is.EqualTo(Result.Success));
            Assert.That(observer.Error, Is.Null);
        }

        [Test]
        public void DisposingSubscriptionStopsEmissions()
        {
            TweenHandle handle = StartTween();
            var observer = new TestObserver();
            IDisposable subscription = handle.ObserveProgress().Subscribe(observer);

            TweenDriver.Tick(0.25f, 0f);
            subscription.Dispose();
            TweenDriver.Tick(0.25f, 0f);
            TweenDriver.Tick(0.5f, 0f);

            Assert.That(observer.Values, Is.EqualTo(_expected2));
            Assert.That(observer.Completion, Is.Null);
        }

        [Test]
        public void SubscribingToDeadHandleCompletesImmediately()
        {
            TweenHandle handle = StartTween();
            TweenDriver.Tick(1f, 0f);

            var observer = new TestObserver();
            using (handle.ObserveProgress().Subscribe(observer)) { }

            Assert.That(observer.Values, Is.Empty);
            Assert.That(observer.Completion, Is.EqualTo(Result.Success));
        }

        [Test]
        public void TerminalValueDeliveredEvenWhenSlotIsReusedBeforeNextUpdate()
        {
            TweenHandle handle = StartTween();
            var observer = new TestObserver();
            using (handle.ObserveProgress().Subscribe(observer))
            {
                TweenDriver.Tick(0.25f, 0f);
                handle.Complete();
                StartTween();
                TweenDriver.Tick(0.25f, 0f);
            }

            Assert.That(observer.Values, Is.EqualTo(_expected3));
            Assert.That(observer.Completion, Is.EqualTo(Result.Success));
        }
    }
}
