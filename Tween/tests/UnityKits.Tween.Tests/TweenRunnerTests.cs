using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Tween.Tests
{
    [TestFixture]
    public sealed class TweenRunnerTests
    {
        private static readonly string[] _expectedSeqStep1 = { "B" };
        private static readonly string[] _expectedSeqStep2 = { "B", "A" };
        private static readonly string[] _expectedSeqStep3 = { "B", "A", "CB" };
        private static readonly string[] _expectedSeqStep4 = { "B", "A", "CB", "C", "SEQ" };

        private sealed class FloatBox
        {
            public float Value;
            public int Calls;
        }

        private sealed class ManualClock : ITweenClock
        {
            public float DeltaTime { get; set; }
        }

        [Test]
        public void FloatTween_InterpolatesAndCompletes()
        {
            using var runner = new TweenRunner();
            var last = -1f;
            var completed = false;

            var handle = runner.To(0f, 10f, 1f, v => last = v).OnComplete(() => completed = true);

            Assert.That(handle.IsActive, Is.True);
            Assert.That(runner.ActiveCount, Is.EqualTo(1));

            runner.Tick(0.25f);
            Assert.That(last, Is.EqualTo(2.5f).Within(1e-4f));
            Assert.That(completed, Is.False);

            runner.Tick(0.75f);
            Assert.That(last, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(completed, Is.True);
            Assert.That(handle.IsActive, Is.False);
            Assert.That(runner.ActiveCount, Is.EqualTo(0));
            Assert.That(runner.TotalCompletedCount, Is.EqualTo(1));
        }

        [Test]
        public void DoubleAndIntTweens_InterpolateCorrectly()
        {
            using var runner = new TweenRunner();
            var dVal = 0.0;
            var iVal = 0;

            runner.To(0.0, 100.0, 1f, v => dVal = v);
            runner.To(0, 10, 1f, v => iVal = v);

            runner.Tick(0.5f);
            Assert.That(dVal, Is.EqualTo(50.0).Within(1e-6));
            Assert.That(iVal, Is.EqualTo(5));

            runner.Tick(0.5f);
            Assert.That(dVal, Is.EqualTo(100.0).Within(1e-6));
            Assert.That(iVal, Is.EqualTo(10));
        }

        [Test]
        public void ZeroDuration_CompletesOnFirstTick()
        {
            using var runner = new TweenRunner();
            var value = 0f;
            var completed = false;

            var handle = runner.To(0f, 42f, 0f, v => value = v).OnComplete(() => completed = true);
            runner.Tick(0.016f);

            Assert.That(value, Is.EqualTo(42f));
            Assert.That(completed, Is.True);
            Assert.That(handle.IsActive, Is.False);
        }

        [Test]
        public void Delay_WaitsBeforeRunning()
        {
            using var runner = new TweenRunner();
            var value = -1f;
            var handle = runner.To(0f, 10f, 1f, v => value = v).SetDelay(0.5f);

            runner.Tick(0.3f);
            Assert.That(value, Is.EqualTo(-1f));
            Assert.That(handle.IsActive, Is.True);

            runner.Tick(0.7f); // 0.2s remaining delay + 0.5s progress
            Assert.That(value, Is.EqualTo(5f).Within(1e-4f));

            runner.Tick(0.5f);
            Assert.That(value, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(handle.IsActive, Is.False);
        }

        [Test]
        public void DelayOnlyTween_InvokesOnComplete()
        {
            using var runner = new TweenRunner();
            var fired = false;
            var handle = runner.Delay(0.5f, () => fired = true);

            runner.Tick(0.4f);
            Assert.That(fired, Is.False);
            Assert.That(handle.IsActive, Is.True);

            runner.Tick(0.1f);
            Assert.That(fired, Is.True);
            Assert.That(handle.IsActive, Is.False);
        }

        [Test]
        public void Loops_RestartYoyoIncremental_WorkCorrectly()
        {
            using var runner = new TweenRunner();
            var yoyoVal = 0f;
            var incVal = 0f;

            var yoyo = runner.To(0f, 10f, 1f, v => yoyoVal = v).SetLoops(2, LoopType.Yoyo);
            var inc = runner.To(0f, 10f, 1f, v => incVal = v).SetLoops(3, LoopType.Incremental);

            runner.Tick(0.5f);
            Assert.That(yoyoVal, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(incVal, Is.EqualTo(5f).Within(1e-4f));

            runner.Tick(1.0f); // elapsed 1.5s -> loop 1, t=0.5
            Assert.That(yoyoVal, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(incVal, Is.EqualTo(15f).Within(1e-4f));

            runner.Tick(0.5f); // elapsed 2.0s -> yoyo done (back to 0), inc loop 2 t=0
            Assert.That(yoyo.IsActive, Is.False);
            Assert.That(yoyoVal, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(inc.IsActive, Is.True);

            runner.Tick(1.0f); // elapsed 3.0s -> inc done (30)
            Assert.That(inc.IsActive, Is.False);
            Assert.That(incVal, Is.EqualTo(30f).Within(1e-4f));
        }

        [Test]
        public void StaleHandle_CannotCancelOrCompleteReusedSlot()
        {
            using var runner = new TweenRunner();
            var first = runner.To(0f, 1f, 1f, _ => { });
            first.Cancel();
            Assert.That(first.IsActive, Is.False);

            var secondVal = 0f;
            var second = runner.To(0f, 10f, 1f, v => secondVal = v);
            Assert.That(second.IsActive, Is.True);

            // Stale handle operations must be no-op
            first.Cancel();
            first.Complete();
            first.Pause();

            Assert.That(second.IsActive, Is.True);
            Assert.That(second.IsPaused, Is.False);

            runner.Tick(0.5f);
            Assert.That(secondVal, Is.EqualTo(5f).Within(1e-4f));
        }

        [Test]
        public void CustomClock_AndUnscaledTimeMode_AreRespected()
        {
            using var runner = new TweenRunner();
            var clock = new ManualClock { DeltaTime = 0.25f };
            var clockVal = 0f;
            var unscaledVal = 0f;
            var scaledVal = 0f;

            runner.To(0f, 10f, 1f, v => clockVal = v).SetClock(clock);
            runner.To(0f, 10f, 1f, v => unscaledVal = v).SetTimeMode(TweenTimeMode.Unscaled);
            runner.To(0f, 10f, 1f, v => scaledVal = v).SetTimeMode(TweenTimeMode.Scaled);

            runner.Tick(0.1f, 0.5f);

            Assert.That(clockVal, Is.EqualTo(2.5f).Within(1e-4f));
            Assert.That(unscaledVal, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(scaledVal, Is.EqualTo(1f).Within(1e-4f));
        }

        [Test]
        public void ReplacePrevious_CancelsOrCompletesPreviousSlot()
        {
            using var runner = new TweenRunner();
            var target = new object();
            var firstCanceled = false;
            var firstVal = 0f;
            var secondVal = 0f;

            var h1 = runner
                .To(0f, 10f, 1f, v => firstVal = v)
                .SetLink(target)
                .SetProperty(TweenProperty.LocalScale)
                .OnCancel(() => firstCanceled = true)
                .ReplacePrevious();

            var h2 = runner
                .To(0f, 20f, 1f, v => secondVal = v)
                .ReplacePrevious(target, TweenProperty.LocalScale, ReplaceBehavior.Cancel);

            Assert.That(h1.IsActive, Is.False);
            Assert.That(firstCanceled, Is.True);
            Assert.That(h2.IsActive, Is.True);
            Assert.That(runner.TotalReplacedCount, Is.EqualTo(1));

            var h3 = runner
                .To(0f, 30f, 1f, _ => { })
                .ReplacePrevious(target, TweenProperty.LocalScale, ReplaceBehavior.Complete);

            Assert.That(h2.IsActive, Is.False);
            Assert.That(secondVal, Is.EqualTo(20f).Within(1e-4f));
            Assert.That(h3.IsActive, Is.True);
            Assert.That(runner.TotalReplacedCount, Is.EqualTo(2));
        }

        [Test]
        public void ReentrantCallbacks_DoNotCorruptStorage()
        {
            using var runner = new TweenRunner();
            var spawnedCompleted = false;

            runner
                .To(0f, 1f, 0.5f, _ => { })
                .OnComplete(() =>
                {
                    runner.To(0f, 1f, 0.5f, _ => { }).OnComplete(() => spawnedCompleted = true);
                });

            runner.Tick(0.5f);
            Assert.That(runner.ActiveCount, Is.EqualTo(1));
            Assert.That(spawnedCompleted, Is.False);

            runner.Tick(0.5f);
            Assert.That(spawnedCompleted, Is.True);
            Assert.That(runner.ActiveCount, Is.EqualTo(0));
        }

        [Test]
        public void Sequence_AppendsJoinsIntervalsAndCallbacks()
        {
            using var runner = new TweenRunner();
            var events = new List<string>();
            var a = 0f;
            var b = 0f;
            var c = 0f;

            var seq = runner
                .Sequence()
                .Append(runner.To(0f, 10f, 1f, v => a = v).OnComplete(() => events.Add("A")))
                .Join(runner.To(0f, 20f, 0.5f, v => b = v).OnComplete(() => events.Add("B")))
                .AppendInterval(0.5f)
                .AppendCallback(() => events.Add("CB"))
                .Append(runner.To(0f, 30f, 1f, v => c = v).OnComplete(() => events.Add("C")))
                .OnComplete(() => events.Add("SEQ"))
                .Play();

            runner.Tick(0.5f);
            Assert.That(a, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(b, Is.EqualTo(20f).Within(1e-4f));
            Assert.That(events, Is.EqualTo(_expectedSeqStep1));

            runner.Tick(0.5f);
            Assert.That(a, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(events, Is.EqualTo(_expectedSeqStep2));

            runner.Tick(0.5f);
            Assert.That(events, Is.EqualTo(_expectedSeqStep3));
            Assert.That(c, Is.EqualTo(0f).Within(1e-4f));

            runner.Tick(1.0f);
            Assert.That(c, Is.EqualTo(30f).Within(1e-4f));
            Assert.That(seq.IsActive, Is.False);
            Assert.That(events, Is.EqualTo(_expectedSeqStep4));
        }

        [Test]
        public void Sequence_CancelCancelsChildren()
        {
            using var runner = new TweenRunner();
            var child = runner.To(0f, 10f, 1f, _ => { });
            var seq = runner.Sequence().Append(child).Play();

            seq.Cancel();

            Assert.That(seq.IsActive, Is.False);
            Assert.That(child.IsActive, Is.False);
            Assert.That(runner.ActiveCount, Is.EqualTo(0));
        }

        [Test]
        public async Task ValueTaskAwait_CompletesAndSupportsCancellation()
        {
            using var runner = new TweenRunner();
            var handle = runner.To(0f, 1f, 0.5f, _ => { });
            var task = handle.ToValueTask();

            Assert.That(task.IsCompleted, Is.False);
            runner.Tick(0.5f);
            await task;
            Assert.That(handle.IsActive, Is.False);

            using var cts = new CancellationTokenSource();
            var handle2 = runner.To(0f, 1f, 1f, _ => { });
            var task2 = handle2.ToValueTask(cts.Token);
            cts.Cancel();

            Assert.ThrowsAsync<OperationCanceledException>(async () => await task2);
            Assert.That(handle2.IsActive, Is.False);
        }

        [Test]
        public async Task ForTarget_ControlsAndWaitsAllTargetTweens()
        {
            using var runner = new TweenRunner();
            var target = new object();

            var h1 = runner.To(0f, 1f, 0.5f, _ => { }).SetLink(target).SetProperty(TweenProperty.LocalPosition);
            var h2 = runner.To(0f, 1f, 1.0f, _ => { }).SetLink(target).SetProperty(TweenProperty.LocalScale);

            Assert.That(runner.ForTarget(target).ActiveCount, Is.EqualTo(2));

            runner.ForTarget(target).Cancel(TweenProperty.LocalPosition);
            Assert.That(h1.IsActive, Is.False);
            Assert.That(h2.IsActive, Is.True);
            Assert.That(runner.ForTarget(target).ActiveCount, Is.EqualTo(1));

            var waitTask = runner.ForTarget(target).WaitAllAsync();
            Assert.That(waitTask.IsCompleted, Is.False);
            runner.Tick(1.0f);
            await waitTask;
            Assert.That(runner.ForTarget(target).ActiveCount, Is.EqualTo(0));
        }

        [Test]
        public void StatefulOverload_InvokesStaticDelegateWithoutCastError()
        {
            using var runner = new TweenRunner();
            var box = new FloatBox();

            runner.To(0f, 100f, 1f, box, static (b, v) =>
            {
                b.Value = v;
                b.Calls++;
            });

            runner.Tick(0.5f);
            Assert.That(box.Value, Is.EqualTo(50f).Within(1e-4f));
            Assert.That(box.Calls, Is.EqualTo(1));
        }
    }
}
