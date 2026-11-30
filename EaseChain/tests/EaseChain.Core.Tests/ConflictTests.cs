using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace EaseChain.Tests
{
    [TestFixture]
    public class ConflictTests
    {
        private sealed class Recorder
        {
            public readonly List<float> Values = new List<float>();
            public int CompletedCount;
            public int CancelledCount;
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

        private static TweenHandle StartKeyed(Recorder recorder, object target, int property)
        {
            return Tween
                .Create(0f, 10f, 1f)
                .SetConflictKey(target, property)
                .Start(recorder, (v, r) => r.Values.Add(v))
                .OnComplete(recorder, r => r.CompletedCount++)
                .OnCancel(recorder, r => r.CancelledCount++);
        }

        [Test]
        public void ThrowingHolderCallbackAbortsStartWithoutOrphaningTheNewTween()
        {
            var target = new object();
            var holderRecorder = new Recorder();
            TweenHandle holder = StartKeyed(holderRecorder, target, 7);
            holder.OnCancel(new object(), s => throw new InvalidOperationException("boom"));

            var newRecorder = new Recorder();
            Assert.Throws<InvalidOperationException>(() => StartKeyed(newRecorder, target, 7));

            TweenEngine.Update(0.5f);
            Assert.That(newRecorder.Values, Is.Empty);

            TweenHandle third = StartKeyed(newRecorder, target, 7);
            Assert.That(third.IsAlive, Is.True);
            TweenEngine.Update(0.5f);
            Assert.That(newRecorder.Values, Is.Not.Empty);
        }

        [Test]
        public void SecondAbsoluteOnSameKeyCancelsFirst()
        {
            var target = new object();
            var first = new Recorder();
            var second = new Recorder();

            TweenHandle firstHandle = StartKeyed(first, target, 1);
            TweenHandle secondHandle = StartKeyed(second, target, 1);

            Assert.That(firstHandle.IsAlive, Is.False);
            Assert.That(first.CancelledCount, Is.EqualTo(1));
            Assert.That(secondHandle.IsAlive, Is.True);

            TweenEngine.Update(1f);
            Assert.That(second.CompletedCount, Is.EqualTo(1));
            Assert.That(first.CompletedCount, Is.EqualTo(0));
        }

        [Test]
        public void SameTargetDifferentPropertyRunsInParallel()
        {
            var target = new object();
            var move = new Recorder();
            var rotate = new Recorder();

            TweenHandle moveHandle = StartKeyed(move, target, 1);
            TweenHandle rotateHandle = StartKeyed(rotate, target, 2);

            Assert.That(moveHandle.IsAlive, Is.True);
            Assert.That(rotateHandle.IsAlive, Is.True);

            TweenEngine.Update(1f);
            Assert.That(move.CompletedCount, Is.EqualTo(1));
            Assert.That(rotate.CompletedCount, Is.EqualTo(1));
        }

        [Test]
        public void RelativeTweenNeverConflicts()
        {
            var target = new object();
            var absolute = new Recorder();
            var relative = new Recorder();

            TweenHandle absoluteHandle = StartKeyed(absolute, target, 1);
            TweenHandle relativeHandle = Tween
                .Create(0f, 10f, 1f)
                .SetRelative()
                .SetConflictKey(target, 1)
                .Start(relative, (v, r) => r.Values.Add(v))
                .OnCancel(relative, r => r.CancelledCount++);

            Assert.That(absoluteHandle.IsAlive, Is.True);
            Assert.That(relativeHandle.IsAlive, Is.True);

            // An absolute claim also leaves a running relative tween alone.
            var third = new Recorder();
            TweenHandle thirdHandle = StartKeyed(third, target, 1);
            Assert.That(absoluteHandle.IsAlive, Is.False);
            Assert.That(relativeHandle.IsAlive, Is.True);
            Assert.That(relative.CancelledCount, Is.EqualTo(0));
            Assert.That(thirdHandle.IsAlive, Is.True);
        }

        [Test]
        public void KeylessTweensNeverInteract()
        {
            var a = new Recorder();
            var b = new Recorder();
            TweenHandle aHandle = Tween.Create(0f, 10f, 1f).Start(a, (v, r) => r.Values.Add(v));
            TweenHandle bHandle = Tween.Create(0f, 10f, 1f).Start(b, (v, r) => r.Values.Add(v));

            Assert.That(aHandle.IsAlive, Is.True);
            Assert.That(bHandle.IsAlive, Is.True);
        }

        [Test]
        public void NewAbsoluteAfterCompletionStartsCleanly()
        {
            var target = new object();
            var first = new Recorder();
            StartKeyed(first, target, 1);
            TweenEngine.Update(1f);
            Assert.That(first.CompletedCount, Is.EqualTo(1));

            var second = new Recorder();
            TweenHandle secondHandle = StartKeyed(second, target, 1);
            Assert.That(secondHandle.IsAlive, Is.True);
            Assert.That(second.CancelledCount, Is.EqualTo(0));

            TweenEngine.Update(1f);
            Assert.That(second.CompletedCount, Is.EqualTo(1));
        }

        [Test]
        public void ConflictChainCancelsOnlyTheCurrentHolder()
        {
            var target = new object();
            var a = new Recorder();
            var b = new Recorder();
            var c = new Recorder();

            StartKeyed(a, target, 1);
            StartKeyed(b, target, 1);
            TweenHandle cHandle = StartKeyed(c, target, 1);

            Assert.That(a.CancelledCount, Is.EqualTo(1));
            Assert.That(b.CancelledCount, Is.EqualTo(1));
            Assert.That(cHandle.IsAlive, Is.True);
        }

        [Test]
        public void ConflictAppliesAcrossGenericPools()
        {
            var target = new object();
            var floatRecorder = new Recorder();
            TweenHandle floatHandle = StartKeyed(floatRecorder, target, 1);

            var vecValues = new List<Vec>();
            int vecCancelled = 0;
            TweenHandle vecHandle = Tween
                .Create<Vec, VecInterpolator>(new Vec(0f, 0f), new Vec(10f, 10f), 1f)
                .SetConflictKey(target, 1)
                .Start(vecValues, (v, s) => s.Add(v))
                .OnCancel(vecValues, s => vecCancelled++);

            Assert.That(floatHandle.IsAlive, Is.False);
            Assert.That(floatRecorder.CancelledCount, Is.EqualTo(1));
            Assert.That(vecHandle.IsAlive, Is.True);
            Assert.That(vecCancelled, Is.EqualTo(0));
        }

        [Test]
        public void ClaimLoopHandlesReentrantStartFromOnCancel()
        {
            var target = new object();
            var a = new Recorder();
            var b = new Recorder();
            var c = new Recorder();
            TweenHandle cHandle = default;

            Tween
                .Create(0f, 10f, 1f)
                .SetConflictKey(target, 1)
                .Start(a, (v, r) => r.Values.Add(v))
                .OnCancel(a, r =>
                {
                    r.CancelledCount++;
                    cHandle = StartKeyed(c, target, 1);
                })
                .OnCancel(a, r => { });

            TweenHandle bHandle = StartKeyed(b, target, 1);

            Assert.That(a.CancelledCount, Is.EqualTo(1));
            Assert.That(c.CancelledCount, Is.EqualTo(1));
            Assert.That(cHandle.IsAlive, Is.False);
            Assert.That(bHandle.IsAlive, Is.True);
        }
    }
}
