using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace UnityKits.EaseChain.Tests
{
    [TestFixture]
    public class ReplacementTests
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

        private static TweenHandle StartReplacing(Recorder recorder, object target, int property)
        {
            return Tween.Create(0f, 10f, 1f).ReplacePrevious(target, property).Start(recorder, (v, r) => r.Values.Add(v)).OnComplete(recorder, r => r.CompletedCount++).OnCancel(recorder, r => r.CancelledCount++);
        }

        [Test]
        public void ThrowingHolderCallbackAbortsStartWithoutOrphaningTheNewTween()
        {
            var target = new object();
            var holderRecorder = new Recorder();
            TweenHandle holder = StartReplacing(holderRecorder, target, 7);
            holder.OnCancel(new object(), s => throw new InvalidOperationException("boom"));

            var newRecorder = new Recorder();
            Assert.Throws<InvalidOperationException>(() => StartReplacing(newRecorder, target, 7));

            TweenDriver.Tick(0.5f, 0f);
            Assert.That(newRecorder.Values, Is.Empty);

            TweenHandle third = StartReplacing(newRecorder, target, 7);
            Assert.That(third.IsAlive, Is.True);
            TweenDriver.Tick(0.5f, 0f);
            Assert.That(newRecorder.Values, Is.Not.Empty);
        }

        [Test]
        public void SecondAbsoluteOnSameTargetAndPropertyCancelsFirst()
        {
            var target = new object();
            var first = new Recorder();
            var second = new Recorder();

            TweenHandle firstHandle = StartReplacing(first, target, 1);
            TweenHandle secondHandle = StartReplacing(second, target, 1);

            Assert.That(firstHandle.IsAlive, Is.False);
            Assert.That(first.CancelledCount, Is.EqualTo(1));
            Assert.That(secondHandle.IsAlive, Is.True);

            TweenDriver.Tick(1f, 0f);
            Assert.That(second.CompletedCount, Is.EqualTo(1));
            Assert.That(first.CompletedCount, Is.EqualTo(0));
        }

        [Test]
        public void SameTargetDifferentPropertyRunsInParallel()
        {
            var target = new object();
            var move = new Recorder();
            var rotate = new Recorder();

            TweenHandle moveHandle = StartReplacing(move, target, 1);
            TweenHandle rotateHandle = StartReplacing(rotate, target, 2);

            Assert.That(moveHandle.IsAlive, Is.True);
            Assert.That(rotateHandle.IsAlive, Is.True);

            TweenDriver.Tick(1f, 0f);
            Assert.That(move.CompletedCount, Is.EqualTo(1));
            Assert.That(rotate.CompletedCount, Is.EqualTo(1));
        }

        [Test]
        public void RelativeTweenNeverReplacesNorIsReplaced()
        {
            var target = new object();
            var absolute = new Recorder();
            var relative = new Recorder();

            TweenHandle absoluteHandle = StartReplacing(absolute, target, 1);
            TweenHandle relativeHandle = Tween.CreateRelative(0f, 10f, 1f).Start(relative, (v, r) => r.Values.Add(v)).OnCancel(relative, r => r.CancelledCount++);

            Assert.That(absoluteHandle.IsAlive, Is.True);
            Assert.That(relativeHandle.IsAlive, Is.True);

            var third = new Recorder();
            TweenHandle thirdHandle = StartReplacing(third, target, 1);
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
            StartReplacing(first, target, 1);
            TweenDriver.Tick(1f, 0f);
            Assert.That(first.CompletedCount, Is.EqualTo(1));

            var second = new Recorder();
            TweenHandle secondHandle = StartReplacing(second, target, 1);
            Assert.That(secondHandle.IsAlive, Is.True);
            Assert.That(second.CancelledCount, Is.EqualTo(0));

            TweenDriver.Tick(1f, 0f);
            Assert.That(second.CompletedCount, Is.EqualTo(1));
        }

        [Test]
        public void ReplacementChainCancelsOnlyTheCurrentHolder()
        {
            var target = new object();
            var a = new Recorder();
            var b = new Recorder();
            var c = new Recorder();

            StartReplacing(a, target, 1);
            StartReplacing(b, target, 1);
            TweenHandle cHandle = StartReplacing(c, target, 1);

            Assert.That(a.CancelledCount, Is.EqualTo(1));
            Assert.That(b.CancelledCount, Is.EqualTo(1));
            Assert.That(cHandle.IsAlive, Is.True);
        }

        [Test]
        public void ReplacementAppliesAcrossGenericPools()
        {
            var target = new object();
            var floatRecorder = new Recorder();
            TweenHandle floatHandle = StartReplacing(floatRecorder, target, 1);

            var vecValues = new List<Vec>();
            int vecCancelled = 0;
            TweenHandle vecHandle = Tween.Create<Vec, VecInterpolator>(new Vec(0f, 0f), new Vec(10f, 10f), 1f).ReplacePrevious(target, 1).Start(vecValues, (v, s) => s.Add(v)).OnCancel(vecValues, s => vecCancelled++);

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
                .ReplacePrevious(target, 1)
                .Start(a, (v, r) => r.Values.Add(v))
                .OnCancel(a, r =>
                {
                    r.CancelledCount++;
                    cHandle = StartReplacing(c, target, 1);
                })
                .OnCancel(a, r => { });

            TweenHandle bHandle = StartReplacing(b, target, 1);

            Assert.That(a.CancelledCount, Is.EqualTo(1));
            Assert.That(c.CancelledCount, Is.EqualTo(1));
            Assert.That(cHandle.IsAlive, Is.False);
            Assert.That(bHandle.IsAlive, Is.True);
        }
    }
}
