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
            var restartVal = 0f;
            var yoyoVal = 0f;
            var yoyoEaseVal = 0f;
            var incVal = 0f;

            var restart = runner.To(0f, 10f, 1f, v => restartVal = v).SetLoops(2, LoopType.Restart);
            var yoyo = runner.To(0f, 10f, 1f, v => yoyoVal = v).SetLoops(2, LoopType.Yoyo);
            var yoyoEase = runner.To(0f, 10f, 1f, v => yoyoEaseVal = v).SetEase(Ease.InQuad).SetLoops(2, LoopType.Yoyo);
            var inc = runner.To(0f, 10f, 1f, v => incVal = v).SetLoops(3, LoopType.Incremental);
            var zeroLoops = runner.To(0f, 10f, 1f, _ => { }).SetLoops(0);
            var infLoops = runner.To(0f, 10f, 1f, _ => { }).SetLoops(-1);

            runner.Tick(0.5f);
            Assert.That(restartVal, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(yoyoVal, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(yoyoEaseVal, Is.EqualTo(2.5f).Within(1e-4f));
            Assert.That(incVal, Is.EqualTo(5f).Within(1e-4f));

            runner.Tick(0.5f); // elapsed 1.0s -> loop 1 start
            Assert.That(zeroLoops.IsActive, Is.False);
            Assert.That(restartVal, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(yoyoVal, Is.EqualTo(10f).Within(1e-4f));

            runner.Tick(0.5f); // elapsed 1.5s -> loop 1, t=0.5
            Assert.That(restartVal, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(yoyoVal, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(yoyoEaseVal, Is.EqualTo(2.5f).Within(1e-4f));
            Assert.That(incVal, Is.EqualTo(15f).Within(1e-4f));

            runner.Tick(0.5f); // elapsed 2.0s -> restart & yoyo done, inc loop 2 t=0
            Assert.That(restart.IsActive, Is.False);
            Assert.That(restartVal, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(yoyo.IsActive, Is.False);
            Assert.That(yoyoVal, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(yoyoEase.IsActive, Is.False);
            Assert.That(yoyoEaseVal, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(inc.IsActive, Is.True);
            Assert.That(infLoops.IsActive, Is.True);

            runner.Tick(1.0f); // elapsed 3.0s -> inc done (30)
            Assert.That(inc.IsActive, Is.False);
            Assert.That(incVal, Is.EqualTo(30f).Within(1e-4f));
            Assert.That(infLoops.IsActive, Is.True);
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

        [Test]
        public async Task ValueTask_CancelWithoutCancelingTween_DoesNotCorruptSubsequentAwaiter()
        {
            using var runner = new TweenRunner();
            using var cts = new CancellationTokenSource();

            var h1 = runner.To(0f, 1f, 1f, _ => { });
            var vt1 = h1.ToValueTask(cancelTweenOnToken: false, cts.Token);
            cts.Cancel();

            var ex = Assert.ThrowsAsync<OperationCanceledException>(async () => await vt1);
            Assert.That(ex!.CancellationToken, Is.EqualTo(cts.Token));
            Assert.That(h1.IsActive, Is.True);

            // Start a second tween and await it; must NOT be prematurely completed when h1 finishes.
            var h2 = runner.To(0f, 1f, 2f, _ => { });
            var vt2 = h2.ToValueTask();

            runner.Tick(1f); // h1 completes, h2 is only halfway
            Assert.That(h1.IsActive, Is.False);
            Assert.That(h2.IsActive, Is.True);
            Assert.That(vt2.IsCompleted, Is.False);

            runner.Tick(1f);
            await vt2;
            Assert.That(h2.IsActive, Is.False);
        }

        [Test]
        public void ValueTask_DoubleGetResult_ThrowsWithoutCorruptingPool()
        {
            using var runner = new TweenRunner();
#pragma warning disable CA2012
            var h1 = runner.To(0f, 1f, 0.5f, _ => { });
            var vt1 = h1.ToValueTask();
            runner.Tick(0.5f);

            var awaiter = vt1.GetAwaiter();
            awaiter.GetResult();
            Assert.Throws<InvalidOperationException>(() => awaiter.GetResult());

            // Subsequent ValueTasks must still work cleanly (pool not corrupted with duplicate entries)
            var h2 = runner.To(0f, 1f, 1f, _ => { });
            var h3 = runner.To(0f, 1f, 2f, _ => { });
            var vt2 = h2.ToValueTask();
            var vt3 = h3.ToValueTask();

            runner.Tick(1f);
            Assert.That(vt2.IsCompleted, Is.True);
            Assert.That(vt3.IsCompleted, Is.False);
            vt2.GetAwaiter().GetResult();

            runner.Tick(1f);
            Assert.That(vt3.IsCompleted, Is.True);
            vt3.GetAwaiter().GetResult();
#pragma warning restore CA2012
        }

        [Test]
        public async Task ValueTask_BackgroundThreadCancellation_CancelsSafelyOnNextTick()
        {
            using var runner = new TweenRunner();
            using var cts = new CancellationTokenSource();

            var h = runner.To(0f, 1f, 1f, _ => { });
            var vt = h.ToValueTask(cancelTweenOnToken: true, cts.Token);

            await Task.Run(() => cts.Cancel());

            var ex = Assert.ThrowsAsync<OperationCanceledException>(async () => await vt);
            Assert.That(ex!.CancellationToken, Is.EqualTo(cts.Token));

            // Deferred cancel drains safely on owner thread's next Tick
            runner.Tick(0.016f);
            Assert.That(h.IsActive, Is.False);
            Assert.That(runner.ActiveCount, Is.EqualTo(0));
        }

        [Test]
        public async Task ValueTask_GetAwaiter_CompletedHandle_AndPreCanceledToken()
        {
            using var runner = new TweenRunner();
            var h = runner.To(0f, 1f, 0.5f, _ => { });
            var directTask = AwaitHandleDirect(h);
            runner.Tick(0.5f);
            await directTask;

            // Already completed handle returns completed ValueTask immediately
            var completedVt = h.ToValueTask();
            Assert.That(completedVt.IsCompleted, Is.True);
            await completedVt;

            // Pre-canceled token cancels tween immediately
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var h2 = runner.To(0f, 1f, 1f, _ => { });
            var preCanceled = h2.ToValueTask(cancelTweenOnToken: true, cts.Token);
            Assert.That(h2.IsActive, Is.False);
            Assert.ThrowsAsync<TaskCanceledException>(async () => await preCanceled);

            static async Task AwaitHandleDirect(TweenHandle handle) => await handle;
        }

        [Test]
        public void Sequence_SetLoopsOnHandle_ThrowsNotSupportedException()
        {
            using var runner = new TweenRunner();
            var seq = runner.Sequence().Append(runner.To(0f, 1f, 0.5f, _ => { })).Play();

            Assert.Throws<NotSupportedException>(() => seq.SetLoops(2));
        }

        [Test]
        public void Sequence_Validation_RejectsInvalidInputsAndDoublePlay()
        {
            using var runner1 = new TweenRunner();
            using var runner2 = new TweenRunner();

            var foreign = runner2.To(0f, 1f, 1f, _ => { });
            Assert.Throws<ArgumentException>(() => runner1.Sequence().Append(foreign));

            var nested = runner1.Sequence().Play();
            Assert.Throws<NotSupportedException>(() => runner1.Sequence().Append(nested));

            var infinite = runner1.To(0f, 1f, 1f, _ => { }).SetLoops(-1);
            Assert.Throws<NotSupportedException>(() => runner1.Sequence().Append(infinite));

            Assert.Throws<ArgumentOutOfRangeException>(() => runner1.Sequence().AppendInterval(float.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => runner1.Sequence().SetDelay(float.PositiveInfinity));

            var builder = runner1.Sequence();
            var emptySeq = builder.Play();
            Assert.Throws<InvalidOperationException>(() => builder.Play());

            runner1.Tick(0.016f);
            Assert.That(emptySeq.IsActive, Is.False);
        }

        [Test]
        public void Sequence_Complete_CompletesChildrenAndCallbacks()
        {
            using var runner = new TweenRunner();
            var val = 0f;
            var cbFired = false;
            var seqDone = false;

            var seq = runner
                .Sequence()
                .Append(runner.To(0f, 50f, 1f, v => val = v))
                .AppendCallback(() => cbFired = true)
                .Append(runner.To(0f, 100f, 0f, _ => { }))
                .OnComplete(() => seqDone = true)
                .Play();

            seq.Complete();

            Assert.That(val, Is.EqualTo(50f).Within(1e-4f));
            Assert.That(cbFired, Is.True);
            Assert.That(seqDone, Is.True);
            Assert.That(seq.IsActive, Is.False);
            Assert.That(runner.ActiveCount, Is.EqualTo(0));
        }

        [Test]
        public void Sequence_ReentrantResizeAndCancelInCallback_StopsExecutionImmediately()
        {
            using var runner = new TweenRunner();
            var afterCancelCalled = false;
            TweenHandle seqHandle = default;

            seqHandle = runner
                .Sequence()
                .AppendCallback(() =>
                {
                    // Spawn enough sequences to force _sequenceStorage Array.Resize
                    for (var i = 0; i < 40; i++)
                    {
                        runner.Sequence().AppendInterval(1f).Play();
                    }

                    seqHandle.Cancel();
                })
                .AppendCallback(() => afterCancelCalled = true)
                .Play();

            runner.Tick(0.1f);

            Assert.That(seqHandle.IsActive, Is.False);
            Assert.That(afterCancelCalled, Is.False);
        }

        [Test]
        public void AdvanceTiming_InfinityAndHugeDeltaTime_DoNotFreeze()
        {
            using var runner = new TweenRunner();
            var finiteVal = 0f;
            var infVal = 0f;

            var finite = runner.To(0f, 10f, 1f, v => finiteVal = v);
            var infinite = runner.To(0f, 10f, 1e-6f, v => infVal = v).SetLoops(-1);

            // Non-finite and negative dt are normalized to 0f
            runner.Tick(float.PositiveInfinity);
            runner.Tick(float.NegativeInfinity);
            runner.Tick(float.NaN);
            runner.Tick(-5f);
            Assert.That(finite.IsActive, Is.True);
            Assert.That(finiteVal, Is.EqualTo(0f).Within(1e-4f));

            // Huge finite dt with tiny duration and infinite loops completes in O(1) without hanging
            runner.Tick(1e20f);
            Assert.That(finite.IsActive, Is.False);
            Assert.That(finiteVal, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(infinite.IsActive, Is.True);
            Assert.That(float.IsFinite(infVal), Is.True);
        }

        [Test]
        public async Task CallbackException_DoesNotSkipOtherTweensOrLeakOrHangWaiters()
        {
            var caught = new List<Exception>();
            var prevHandler = TweenRunner.UnhandledException;
            TweenRunner.UnhandledException = ex => caught.Add(ex);
            try
            {
                using var runner = new TweenRunner();
                var secondVal = 0f;
                var secondCompleted = false;

                var bad = runner
                    .To(0f, 1f, 0.5f, _ => throw new InvalidOperationException("setter boom"))
                    .OnComplete(() => throw new InvalidOperationException("complete boom"));
                var good = runner.To(0f, 10f, 0.5f, v => secondVal = v).OnComplete(() => secondCompleted = true);

                var waiter = bad.ToValueTask();

                Assert.DoesNotThrow(() => runner.Tick(0.5f));

                Assert.That(bad.IsActive, Is.False);
                Assert.That(good.IsActive, Is.False);
                Assert.That(secondVal, Is.EqualTo(10f).Within(1e-4f));
                Assert.That(secondCompleted, Is.True);
                Assert.That(runner.ActiveCount, Is.EqualTo(0));
                Assert.That(caught.Count, Is.GreaterThanOrEqualTo(2));

                await waiter;
            }
            finally
            {
                TweenRunner.UnhandledException = prevHandler;
            }
        }

        [Test]
        public void From_IntWidensToFloatAndDouble_AndMismatchedTypeThrows()
        {
            using var runner = new TweenRunner();
            var fVal = -1f;
            var dVal = -1.0;

            runner.To(50f, 100f, 1f, v => fVal = v).From(0);
            runner.To(50.0, 100.0, 1f, v => dVal = v).From(0);

            runner.Tick(0.5f);
            Assert.That(fVal, Is.EqualTo(50f).Within(1e-4f));
            Assert.That(dVal, Is.EqualTo(50.0).Within(1e-6));

            var intHandle = runner.To(0, 10, 1f, _ => { });
            Assert.Throws<InvalidOperationException>(() => intHandle.From(1.5f));
            Assert.Throws<InvalidOperationException>(() => intHandle.From(1.5));
        }

        [Test]
        public void LazyGetter_ReadsStartValueAfterDelay_AndOnImmediateComplete()
        {
            using var runner = new TweenRunner();
            var box = new FloatBox { Value = 10f };

            // Delayed lazy tween should capture start value AFTER delay expires
            runner.To(box, static b => b.Value, 100f, 1f, static (b, v) => b.Value = v).SetDelay(0.5f);

            runner.Tick(0.25f);
            box.Value = 50f; // Mutate during delay
            runner.Tick(0.75f); // 0.25s delay remaining + 0.5s progress from 50 -> 100 = 75
            Assert.That(box.Value, Is.EqualTo(75f).Within(1e-3f));

            // Immediate Complete() before first tick with Yoyo 2 loops should initialize start value via getter
            var box2 = new FloatBox { Value = 42f };
            var h2 = runner
                .To(box2, static b => b.Value, 100f, 1f, static (b, v) => b.Value = v)
                .SetLoops(2, LoopType.Yoyo);
            h2.Complete();
            Assert.That(box2.Value, Is.EqualTo(42f).Within(1e-3f));
        }

        [Test]
        public void RunnerId_GenerationPreventsStaleHandleCollisionAcrossRunners()
        {
            TweenHandle oldHandle;
            using (var runner1 = new TweenRunner())
            {
                oldHandle = runner1.To(0f, 1f, 1f, _ => { });
                Assert.That(oldHandle.IsActive, Is.True);
            }

            using var runner2 = new TweenRunner();
            var newHandle = runner2.To(0f, 10f, 1f, _ => { });

            // Old handle from disposed runner1 must NOT match or cancel runner2's tween
            Assert.That(oldHandle.IsActive, Is.False);
            oldHandle.Cancel();
            oldHandle.Complete();
            Assert.That(newHandle.IsActive, Is.True);
        }

        [Test]
        public void ForTarget_CancelAndCompleteProperty_IncludesNonSlottedTweens()
        {
            using var runner = new TweenRunner();
            var target = new object();
            var v1 = 0f;
            var v2 = 0f;

            // h1 is registered in SlotTable via ReplacePrevious; h2 is NOT in SlotTable
            var h1 = runner
                .To(0f, 10f, 1f, v => v1 = v)
                .SetLink(target)
                .SetProperty(TweenProperty.Position)
                .ReplacePrevious();
            var h2 = runner.To(0f, 20f, 1f, v => v2 = v).SetLink(target).SetProperty(TweenProperty.Position);

            runner.ForTarget(target).Complete(TweenProperty.Position);
            Assert.That(h1.IsActive, Is.False);
            Assert.That(h2.IsActive, Is.False);
            Assert.That(v1, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(v2, Is.EqualTo(20f).Within(1e-4f));

            var h3 = runner
                .To(0f, 10f, 1f, _ => { })
                .SetLink(target)
                .SetProperty(TweenProperty.Alpha)
                .ReplacePrevious();
            var h4 = runner.To(0f, 20f, 1f, _ => { }).SetLink(target).SetProperty(TweenProperty.Alpha);

            runner.ForTarget(target).Cancel(TweenProperty.Alpha);
            Assert.That(h3.IsActive, Is.False);
            Assert.That(h4.IsActive, Is.False);
        }

        [Test]
        public async Task WaitAllAsync_EmptyAndCanceled_WorkCorrectly()
        {
            using var runner = new TweenRunner();
            var target = new object();

            // Empty target returns completed ValueTask synchronously
            var emptyTask = runner.ForTarget(target).WaitAllAsync();
            Assert.That(emptyTask.IsCompleted, Is.True);
            await emptyTask;

            // Canceled token throws OperationCanceledException without canceling target tweens
            using var cts = new CancellationTokenSource();
            var h = runner.To(0f, 1f, 1f, _ => { }).SetLink(target);
            var waitTask = runner.ForTarget(target).WaitAllAsync(cts.Token);
            cts.Cancel();

            Assert.ThrowsAsync<OperationCanceledException>(async () => await waitTask);
            Assert.That(h.IsActive, Is.True);
        }

        [Test]
        public void PauseResume_CallbackExclusivity_BulkCancel_AndDisposedRunner()
        {
            using var runner = new TweenRunner();
            var val = 0f;
            var completed = false;
            var canceled = false;

            var h = runner
                .To(0f, 10f, 1f, v => val = v)
                .OnComplete(() => completed = true)
                .OnCancel(() => canceled = true);

            h.Pause();
            Assert.That(h.IsPaused, Is.True);
            runner.Tick(0.5f);
            Assert.That(val, Is.EqualTo(0f));

            h.Resume();
            Assert.That(h.IsPaused, Is.False);
            runner.Tick(0.5f);
            Assert.That(val, Is.EqualTo(5f).Within(1e-4f));

            h.Complete();
            Assert.That(completed, Is.True);
            Assert.That(canceled, Is.False);

            // Bulk allocation & O(1) swap-remove cancellation
            var handles = new TweenHandle[200];
            for (var i = 0; i < handles.Length; i++)
            {
                handles[i] = runner.To(0f, 1f, 1f, _ => { });
            }

            Assert.That(runner.ActiveCount, Is.EqualTo(200));
            for (var i = 0; i < handles.Length; i += 2)
            {
                handles[i].Cancel();
            }

            Assert.That(runner.ActiveCount, Is.EqualTo(100));
            runner.CancelAll();
            Assert.That(runner.ActiveCount, Is.EqualTo(0));
            Assert.That(runner.PeakActiveCount, Is.GreaterThanOrEqualTo(200));

            // TweenProperty.Create validation and caching
            var p1 = TweenProperty.Create("CustomProp");
            var p2 = TweenProperty.Create("CustomProp");
            Assert.That(p1, Is.EqualTo(p2));
            Assert.That(p1.Name, Is.EqualTo("CustomProp"));
            Assert.Throws<ArgumentException>(() => TweenProperty.Create(" "));

            // Disposed runner throws on new starts and ignores ticks
            runner.Dispose();
            Assert.Throws<ObjectDisposedException>(() => runner.To(0f, 1f, 1f, _ => { }));
            Assert.DoesNotThrow(() => runner.Tick(0.1f));
        }

        [Test]
        public void InterpolateInt_LargeRangeAndOvershoot_DoesNotOverflow()
        {
            using var runner = new TweenRunner();
            var val = 0;
            runner.To(int.MinValue + 1, int.MaxValue, 1f, v => val = v).SetEase(Ease.OutBack);

            runner.Tick(0.5f);
            Assert.That(val, Is.InRange(int.MinValue, int.MaxValue));

            runner.Tick(0.5f);
            Assert.That(val, Is.EqualTo(int.MaxValue));
        }

        [Test]
        public void ReentrantCallbacks_CancelAllAndReplaceChain_DoNotCorruptStorage()
        {
            using var runner = new TweenRunner();
            var target = new object();
            var chainDepth = 0;

            var allowChain = true;
            void StartChain()
            {
                chainDepth++;
                runner
                    .To(0f, 1f, 1f, _ => { })
                    .SetLink(target)
                    .SetProperty(TweenProperty.Opacity)
                    .OnCancel(() =>
                    {
                        if (allowChain && chainDepth < 25)
                        {
                            StartChain();
                        }
                    })
                    .ReplacePrevious();
            }

            StartChain();
            StartChain(); // Triggers recursive ReplacePrevious capped by MaxReentrancyDepth
            Assert.That(chainDepth, Is.LessThanOrEqualTo(20));

            // CancelAll inside OnComplete
            allowChain = false;
            runner.To(0f, 1f, 0.5f, _ => { }).OnComplete(() => runner.CancelAll());
            runner.To(0f, 1f, 1f, _ => { });
            runner.Tick(0.5f);
            Assert.That(runner.ActiveCount, Is.EqualTo(0));
        }
    }
}
