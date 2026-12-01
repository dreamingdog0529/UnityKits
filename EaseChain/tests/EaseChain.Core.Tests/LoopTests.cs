using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace EaseChain.Tests
{
    [TestFixture]
    public class LoopTests
    {
        private sealed class Recorder
        {
            public readonly List<float> Values = new List<float>();
            public int CompletedCount;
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

        [Test]
        public void RestartLoopsReplayFromStart()
        {
            var recorder = new Recorder();
            TweenHandle handle = Tween
                .Create(0f, 10f, 1f)
                .SetLoops(2)
                .Start(recorder, (v, r) => r.Values.Add(v))
                .OnComplete(recorder, r => r.CompletedCount++);

            TweenEngine.Update(0.5f);
            TweenEngine.Update(0.5f);
            TweenEngine.Update(0.5f);
            Assert.That(handle.IsAlive, Is.True);
            TweenEngine.Update(0.5f);

            Assert.That(recorder.Values, Is.EqualTo(new[] { 5f, 0f, 5f, 10f }));
            Assert.That(recorder.CompletedCount, Is.EqualTo(1));
            Assert.That(handle.IsAlive, Is.False);
        }

        [Test]
        public void YoyoWithEvenLoopsEndsAtStart()
        {
            var recorder = new Recorder();
            Tween
                .Create(0f, 10f, 1f)
                .SetLoops(2, LoopType.Yoyo)
                .Start(recorder, (v, r) => r.Values.Add(v))
                .OnComplete(recorder, r => r.CompletedCount++);

            TweenEngine.Update(0.5f);
            TweenEngine.Update(0.5f);
            TweenEngine.Update(0.5f);
            TweenEngine.Update(0.5f);

            Assert.That(recorder.Values, Is.EqualTo(new[] { 5f, 10f, 5f, 0f }));
            Assert.That(recorder.CompletedCount, Is.EqualTo(1));
        }

        [Test]
        public void YoyoWithOddLoopsEndsAtTarget()
        {
            var recorder = new Recorder();
            Tween
                .Create(0f, 10f, 1f)
                .SetLoops(3, LoopType.Yoyo)
                .Start(recorder, (v, r) => r.Values.Add(v));

            for (int i = 0; i < 6; i++)
            {
                TweenEngine.Update(0.5f);
            }

            Assert.That(recorder.Values[recorder.Values.Count - 1], Is.EqualTo(10f));
        }

        [Test]
        public void InfiniteLoopsNeverCompleteButCompleteMethodFinishes()
        {
            var recorder = new Recorder();
            TweenHandle handle = Tween
                .Create(0f, 10f, 1f)
                .SetLoops(-1)
                .Start(recorder, (v, r) => r.Values.Add(v))
                .OnComplete(recorder, r => r.CompletedCount++);

            for (int i = 0; i < 10; i++)
            {
                TweenEngine.Update(1f);
            }
            Assert.That(handle.IsAlive, Is.True);
            Assert.That(recorder.CompletedCount, Is.EqualTo(0));

            handle.Complete();

            Assert.That(handle.IsAlive, Is.False);
            Assert.That(recorder.CompletedCount, Is.EqualTo(1));
            Assert.That(recorder.Values[recorder.Values.Count - 1], Is.EqualTo(10f));
        }

        [Test]
        public void CompleteDuringDelayFinishesFirstIteration()
        {
            var recorder = new Recorder();
            TweenHandle handle = Tween
                .Create(0f, 10f, 1f)
                .SetDelay(0.5f)
                .Start(recorder, (v, r) => r.Values.Add(v))
                .OnComplete(recorder, r => r.CompletedCount++);

            handle.Complete();

            Assert.That(recorder.Values, Is.EqualTo(new[] { 10f }));
            Assert.That(recorder.CompletedCount, Is.EqualTo(1));
            Assert.That(handle.IsAlive, Is.False);
        }

        [Test]
        public void InvalidLoopCountsThrow()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Tween.Create(0f, 1f, 1f).SetLoops(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => Tween.Create(0f, 1f, 1f).SetLoops(-2));
        }

        [Test]
        public void ZeroDurationIgnoresLoopCount()
        {
            var finite = new Recorder();
            Tween
                .Create(0f, 10f, 0f)
                .SetLoops(3)
                .Start(finite, (v, r) => r.Values.Add(v))
                .OnComplete(finite, r => r.CompletedCount++);
            var infinite = new Recorder();
            Tween
                .Create(0f, 10f, 0f)
                .SetLoops(-1)
                .Start(infinite, (v, r) => r.Values.Add(v))
                .OnComplete(infinite, r => r.CompletedCount++);

            TweenEngine.Update(0.25f);

            Assert.That(finite.Values, Is.EqualTo(new[] { 10f }));
            Assert.That(finite.CompletedCount, Is.EqualTo(1));
            Assert.That(infinite.Values, Is.EqualTo(new[] { 10f }));
            Assert.That(infinite.CompletedCount, Is.EqualTo(1));
        }

        [Test]
        public void RelativeRestartAccumulatesEachPlay()
        {
            var recorder = new Recorder();
            Tween
                .Create(0f, 10f, 1f)
                .SetLoops(2)
                .SetRelative()
                .Start(recorder, (v, r) => r.Values.Add(v));

            TweenEngine.Update(0.5f);
            TweenEngine.Update(0.5f);
            TweenEngine.Update(0.5f);
            TweenEngine.Update(0.5f);

            Assert.That(recorder.Values, Is.EqualTo(new[] { 5f, 10f, 15f, 20f }));
        }

        [Test]
        public void RelativeYoyoOscillatesAroundOrigin()
        {
            var recorder = new Recorder();
            Tween
                .Create(100f, 10f, 1f)
                .SetLoops(2, LoopType.Yoyo)
                .SetRelative()
                .Start(recorder, (v, r) => r.Values.Add(v));

            TweenEngine.Update(0.5f);
            TweenEngine.Update(0.5f);
            TweenEngine.Update(0.5f);
            TweenEngine.Update(0.5f);

            Assert.That(recorder.Values, Is.EqualTo(new[] { 105f, 110f, 105f, 100f }));
        }

        [Test]
        public void RelativeSinglePlayEndsAtOriginPlusDelta()
        {
            var recorder = new Recorder();
            Tween.Create(5f, 10f, 1f).SetRelative().Start(recorder, (v, r) => r.Values.Add(v));

            TweenEngine.Update(1f);

            Assert.That(recorder.Values, Is.EqualTo(new[] { 15f }));
        }
    }
}
