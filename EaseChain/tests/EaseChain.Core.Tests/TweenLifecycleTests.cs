using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace UnityKits.EaseChain.Tests
{
    [TestFixture]
    public class TweenLifecycleTests
    {
        private static readonly float[] _expected9 = new[] { 5f };
        private static readonly string[] _expected8 = new[] { "completed" };
        private static readonly string[] _expected7 = new[] { "cancelled" };
        private static readonly double[] _expected6 = new[] { 0.5 };
        private static readonly float[] _expected5 = new[] { 7.5f };
        private static readonly string[] _expected4 = new[] { "first", "second" };
        private static readonly float[] _expected3 = new[] { 10f };
        private static readonly float[] _expected2 = new[] { 2.5f };
        private static readonly float[] _expected = new[] { 2.5f, 5f, 7.5f, 10f };

        private sealed class Recorder
        {
            public readonly List<float> Values = new List<float>();
            public int CompletedCount;
            public int CancelledCount;
            public readonly List<string> Order = new List<string>();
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

        private static TweenHandle StartFloat(Recorder recorder, float from = 0f, float to = 10f, float duration = 1f)
        {
            return Tween.Create(from, to, duration).Start(recorder, (v, r) => r.Values.Add(v));
        }

        [Test]
        public void TweenProgressesAndCompletes()
        {
            var recorder = new Recorder();
            TweenHandle handle = StartFloat(recorder).OnComplete(recorder, r => r.CompletedCount++);

            TweenDriver.Tick(0.25f, 0f);
            TweenDriver.Tick(0.25f, 0f);
            TweenDriver.Tick(0.25f, 0f);
            Assert.That(handle.IsAlive, Is.True);
            TweenDriver.Tick(0.25f, 0f);

            Assert.That(recorder.Values, Is.EqualTo(_expected));
            Assert.That(recorder.CompletedCount, Is.EqualTo(1));
            Assert.That(handle.IsAlive, Is.False);
        }

        [Test]
        public void DelaySuppressesUpdatesThenPlays()
        {
            var recorder = new Recorder();
            Tween.Create(0f, 10f, 1f).SetDelay(0.5f).Start(recorder, (v, r) => r.Values.Add(v));

            TweenDriver.Tick(0.25f, 0f);
            TweenDriver.Tick(0.25f, 0f);
            Assert.That(recorder.Values, Is.Empty);

            TweenDriver.Tick(0.25f, 0f);
            Assert.That(recorder.Values, Is.EqualTo(_expected2));
        }

        [Test]
        public void NegativeDelayBehavesAsZero()
        {
            var recorder = new Recorder();
            Tween.Create(0f, 10f, 1f).SetDelay(-1f).Start(recorder, (v, r) => r.Values.Add(v));

            TweenDriver.Tick(0.25f, 0f);
            Assert.That(recorder.Values, Is.EqualTo(_expected2));
        }

        [Test]
        public void ZeroDurationCompletesOnFirstUpdate()
        {
            var recorder = new Recorder();
            TweenHandle handle = StartFloat(recorder, 0f, 10f, 0f).OnComplete(recorder, r => r.CompletedCount++);

            TweenDriver.Tick(0.25f, 0f);

            Assert.That(recorder.Values, Is.EqualTo(_expected3));
            Assert.That(recorder.CompletedCount, Is.EqualTo(1));
            Assert.That(handle.IsAlive, Is.False);
        }

        [Test]
        public void InvalidDurationThrows()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Tween.Create(0f, 1f, -1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => Tween.Create(0f, 1f, float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => Tween.Create(0f, 1f, float.PositiveInfinity));
        }

        [Test]
        public void InvalidDelayThrows()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Tween.Create(0f, 1f, 1f).SetDelay(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => Tween.Create(0f, 1f, 1f).SetDelay(float.PositiveInfinity));
        }

        [Test]
        public void InvalidDeltaTimeThrows()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => TweenDriver.Tick(-0.1f, 0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => TweenDriver.Tick(float.NaN, 0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => TweenDriver.Tick(float.PositiveInfinity, 0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => TweenDriver.Tick(0f, -0.1f));
        }

        [Test]
        public void CancelStopsTweenAndFiresOnCancelOnce()
        {
            var recorder = new Recorder();
            TweenHandle handle = StartFloat(recorder).OnCancel(recorder, r => r.CancelledCount++).OnComplete(recorder, r => r.CompletedCount++);

            TweenDriver.Tick(0.25f, 0f);
            handle.Cancel();
            handle.Cancel();
            TweenDriver.Tick(0.25f, 0f);

            Assert.That(recorder.Values, Is.EqualTo(_expected2));
            Assert.That(recorder.CancelledCount, Is.EqualTo(1));
            Assert.That(recorder.CompletedCount, Is.EqualTo(0));
            Assert.That(handle.IsAlive, Is.False);
            Assert.That(handle.Finish, Is.EqualTo(TweenFinish.Cancelled));
        }

        [Test]
        public void StaleHandleDoesNotAffectNewTween()
        {
            var first = new Recorder();
            TweenHandle stale = StartFloat(first);
            stale.Cancel();

            var second = new Recorder();
            TweenHandle live = StartFloat(second);

            Assert.That(stale.IsAlive, Is.False);
            Assert.That(stale.Finish, Is.EqualTo(TweenFinish.None));
            Assert.That(stale.Progress, Is.EqualTo(0f));

            stale.Cancel();
            stale.Complete();
            Assert.That(live.IsAlive, Is.True);

            TweenDriver.Tick(0.25f, 0f);
            Assert.That(second.Values, Is.EqualTo(_expected2));
        }

        [Test]
        public void FinishedEventFiresOncePerFinishWithReasonAndProgress()
        {
            var events = new List<TweenFinishInfo>();
            Action<TweenFinishInfo> listener = e => events.Add(e);
            TweenEngine.Finished += listener;
            try
            {
                var recorder = new Recorder();
                TweenHandle completed = StartFloat(recorder);
                TweenHandle cancelled = StartFloat(new Recorder());
                TweenDriver.Tick(0.5f, 0f);
                cancelled.Cancel();
                TweenDriver.Tick(0.5f, 0f);

                Assert.That(events.Count, Is.EqualTo(2));
                Assert.That(events[0].Handle, Is.EqualTo(cancelled));
                Assert.That(events[0].Finish, Is.EqualTo(TweenFinish.Cancelled));
                Assert.That(events[0].Progress, Is.EqualTo(0.5f).Within(1e-6f));
                Assert.That(events[1].Handle, Is.EqualTo(completed));
                Assert.That(events[1].Finish, Is.EqualTo(TweenFinish.Completed));
                Assert.That(events[1].Progress, Is.EqualTo(1f));
            }
            finally
            {
                TweenEngine.Finished -= listener;
            }
        }

        [Test]
        public void TweenCreatedInsideOnCompleteIsNotUpdatedInSamePass()
        {
            var outer = new Recorder();
            var inner = new Recorder();
            TweenHandle innerHandle = default;
            StartFloat(outer)
                .OnComplete(outer, r =>
                {
                    r.CompletedCount++;
                    innerHandle = StartFloat(inner);
                });

            TweenDriver.Tick(1f, 0f);
            Assert.That(outer.CompletedCount, Is.EqualTo(1));
            Assert.That(inner.Values, Is.Empty);
            Assert.That(innerHandle.IsAlive, Is.True);

            TweenDriver.Tick(0.25f, 0f);
            Assert.That(inner.Values, Is.EqualTo(_expected2));
        }

        [Test]
        public void CancellingAnotherTweenFromOnUpdateStopsIt()
        {
            var a = new Recorder();
            var b = new Recorder();
            TweenHandle bHandle = default;
            bool armed = false;
            Tween
                .Create(0f, 10f, 1f)
                .Start(a, (v, r) =>
                {
                    r.Values.Add(v);
                    if (armed)
                    {
                        bHandle.Cancel();
                    }
                });
            bHandle = StartFloat(b).OnCancel(b, r => r.CancelledCount++);

            TweenDriver.Tick(0.25f, 0f);
            armed = true;
            TweenDriver.Tick(0.25f, 0f);

            Assert.That(b.CancelledCount, Is.EqualTo(1));
            Assert.That(bHandle.IsAlive, Is.False);

            int countAfterCancel = b.Values.Count;
            TweenDriver.Tick(0.25f, 0f);
            Assert.That(b.Values.Count, Is.EqualTo(countAfterCancel));
        }

        [Test]
        public void CompletingAnotherTweenFromOnUpdateFinishesIt()
        {
            var a = new Recorder();
            var b = new Recorder();
            TweenHandle bHandle = default;
            bool armed = false;
            Tween
                .Create(0f, 10f, 1f)
                .Start(a, (v, r) =>
                {
                    r.Values.Add(v);
                    if (armed)
                    {
                        bHandle.Complete();
                    }
                });
            bHandle = StartFloat(b).OnComplete(b, r => r.CompletedCount++);

            TweenDriver.Tick(0.25f, 0f);
            armed = true;
            TweenDriver.Tick(0.25f, 0f);

            Assert.That(b.Values[b.Values.Count - 1], Is.EqualTo(10f));
            Assert.That(b.CompletedCount, Is.EqualTo(1));
            Assert.That(bHandle.IsAlive, Is.False);

            int countAfterComplete = b.Values.Count;
            TweenDriver.Tick(0.25f, 0f);
            Assert.That(b.Values.Count, Is.EqualTo(countAfterComplete));
        }

        [Test]
        public void MultipleOnCompleteRegistrationsFireInOrder()
        {
            var recorder = new Recorder();
            StartFloat(recorder).OnComplete(recorder, r => r.Order.Add("first")).OnComplete(recorder, r => r.Order.Add("second"));

            TweenDriver.Tick(1f, 0f);

            Assert.That(recorder.Order, Is.EqualTo(_expected4));
        }

        [Test]
        public void RegisteringOnDeadHandleIsNoOp()
        {
            var recorder = new Recorder();
            TweenHandle handle = StartFloat(recorder);
            TweenDriver.Tick(1f, 0f);

            Assert.DoesNotThrow(() => handle.OnComplete(recorder, r => r.CompletedCount++));
            TweenDriver.Tick(0.25f, 0f);
            Assert.That(recorder.CompletedCount, Is.EqualTo(0));
        }

        [Test]
        public void ActiveCountTracksLiveTweens()
        {
            Assert.That(TweenEngine.ActiveCount, Is.EqualTo(0));
            TweenHandle a = StartFloat(new Recorder());
            StartFloat(new Recorder());
            Assert.That(TweenEngine.ActiveCount, Is.EqualTo(2));
            a.Cancel();
            Assert.That(TweenEngine.ActiveCount, Is.EqualTo(1));
        }

        [Test]
        public void UpdatedFiresOncePerPass()
        {
            int count = 0;
            Action listener = () => count++;
            TweenEngine.Updated += listener;
            try
            {
                TweenDriver.Tick(0.1f, 0f);
                TweenDriver.Tick(0.1f, 0f);
                TweenDriver.Tick(0f, 0.1f);
                Assert.That(count, Is.EqualTo(3));
            }
            finally
            {
                TweenEngine.Updated -= listener;
            }
        }

        [Test]
        public void ClearCancelsEveryLiveTween()
        {
            var recorders = new[] { new Recorder(), new Recorder(), new Recorder() };
            foreach (Recorder recorder in recorders)
            {
                StartFloat(recorder).OnCancel(recorder, r => r.CancelledCount++);
            }

            TweenEngine.Clear();

            Assert.That(TweenEngine.ActiveCount, Is.EqualTo(0));
            foreach (Recorder recorder in recorders)
            {
                Assert.That(recorder.CancelledCount, Is.EqualTo(1));
            }
        }

        [Test]
        public void ProgressIsRawNotEased()
        {
            var recorder = new Recorder();
            TweenHandle handle = Tween.Create(0f, 10f, 1f).SetEase(Ease.OutQuad).Start(recorder, (v, r) => r.Values.Add(v));

            Assert.That(handle.Progress, Is.EqualTo(0f));
            TweenDriver.Tick(0.5f, 0f);

            Assert.That(recorder.Values, Is.EqualTo(_expected5));
            Assert.That(handle.Progress, Is.EqualTo(0.5f).Within(1e-6f));
        }

        [Test]
        public void ProgressIsZeroDuringDelay()
        {
            var recorder = new Recorder();
            TweenHandle handle = Tween.Create(0f, 10f, 1f).SetDelay(0.5f).Start(recorder, (v, r) => r.Values.Add(v));

            TweenDriver.Tick(0.25f, 0f);
            Assert.That(handle.Progress, Is.EqualTo(0f));
        }

        [Test]
        public void CustomEaseShapesValues()
        {
            var recorder = new Recorder();
            Tween.Create(0f, 10f, 1f).SetEase(t => t * t).Start(recorder, (v, r) => r.Values.Add(v));

            TweenDriver.Tick(0.5f, 0f);
            Assert.That(recorder.Values, Is.EqualTo(_expected2));
        }

        [Test]
        public void UnscaledTweenAdvancesOnlyOnUpdateUnscaled()
        {
            var recorder = new Recorder();
            Tween.Create(0f, 10f, 1f).SetUnscaledTime().Start(recorder, (v, r) => r.Values.Add(v));

            TweenDriver.Tick(0.25f, 0f);
            Assert.That(recorder.Values, Is.Empty);

            TweenDriver.Tick(0f, 0.25f);
            Assert.That(recorder.Values, Is.EqualTo(_expected2));
        }

        [Test]
        public void DoubleTweenProgresses()
        {
            var values = new List<double>();
            Tween.Create(0.0, 1.0, 1.0f).Start(values, (v, s) => s.Add(v));

            TweenDriver.Tick(0.5f, 0f);
            Assert.That(values, Is.EqualTo(_expected6));
        }

        private sealed class CancelThenThrowState
        {
            public TweenHandle Handle;
        }

        [Test]
        public void ExceptionAfterCancelRequestStillPerformsTheCancel()
        {
            var state = new CancelThenThrowState();
            var cancelled = new List<string>();
            TweenHandle handle = Tween
                .Create(0f, 10f, 1f)
                .Start(state, (v, s) =>
                {
                    s.Handle.Cancel();
                    throw new InvalidOperationException("boom");
                });
            state.Handle = handle;
            handle.OnCancel(cancelled, s => s.Add("cancelled"));

            Assert.Throws<InvalidOperationException>(() => TweenDriver.Tick(0.1f, 0f));

            Assert.That(handle.IsAlive, Is.False);
            Assert.That(handle.Finish, Is.EqualTo(TweenFinish.Cancelled));
            Assert.That(cancelled, Is.EqualTo(_expected7));
        }

        [Test]
        public void HandleCallbacksAcceptStateTypesDifferentFromTheUpdateState()
        {
            var updateState = new Recorder();
            var completeState = new List<string>();
            var cancelState = new List<string>();

            TweenHandle completed = StartFloat(updateState).OnComplete(completeState, s => s.Add("completed"));
            TweenHandle cancelled = StartFloat(new Recorder()).OnCancel(cancelState, s => s.Add("cancelled"));

            cancelled.Cancel();
            TweenDriver.Tick(1f, 0f);

            Assert.That(completeState, Is.EqualTo(_expected8));
            Assert.That(cancelState, Is.EqualTo(_expected7));
            Assert.That(completed.IsAlive, Is.False);
        }

        [Test]
        public void ClosureStartOverloadWorks()
        {
            var values = new List<float>();
            Tween.Create(0f, 10f, 1f).Start(v => values.Add(v));

            TweenDriver.Tick(0.5f, 0f);
            Assert.That(values, Is.EqualTo(_expected9));
        }
    }
}
