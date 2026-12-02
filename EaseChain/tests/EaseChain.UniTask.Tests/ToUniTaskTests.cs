using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.EaseChain.Tests
{
    [TestFixture]
    public class ToUniTaskTests
    {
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
        public async Task AwaitCompletesWhenTweenCompletes()
        {
            TweenHandle handle = StartTween();
            UniTask task = handle.ToUniTask();
            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Pending));

            TweenDriver.Tick(1f, 0f);

            await task;
            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        public void CancellingTweenCancelsTheAwait()
        {
            TweenHandle handle = StartTween();
            UniTask task = handle.ToUniTask();

            handle.Cancel();

            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Canceled));
            Assert.ThrowsAsync<OperationCanceledException>(async () => await task);
        }

        [Test]
        public void CancellingTokenCancelsTweenAndAwait()
        {
            TweenHandle handle = StartTween();
            using (var cts = new CancellationTokenSource())
            {
                UniTask task = handle.ToUniTask(cts.Token);

                cts.Cancel();

                Assert.That(handle.IsAlive, Is.False);
                Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Canceled));
            }
        }

        [Test]
        public async Task AlreadyCompletedHandleReturnsCompletedTask()
        {
            TweenHandle handle = StartTween();
            TweenDriver.Tick(1f, 0f);

            UniTask task = handle.ToUniTask();

            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            await task;
        }

        [Test]
        public void AlreadyCancelledHandleReturnsCancelledTask()
        {
            TweenHandle handle = StartTween();
            handle.Cancel();

            UniTask task = handle.ToUniTask();

            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Canceled));
        }

        [Test]
        public void ReusedSlotHandleReturnsCancelledTask()
        {
            TweenHandle stale = StartTween();
            stale.Cancel();
            StartTween();

            Assert.That(stale.Finish, Is.EqualTo(TweenFinish.None));
            UniTask task = stale.ToUniTask();

            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Canceled));
        }

        [Test]
        public void PreCancelledTokenCancelsTween()
        {
            TweenHandle handle = StartTween();
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                UniTask task = handle.ToUniTask(cts.Token);

                Assert.That(handle.IsAlive, Is.False);
                Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Canceled));
            }
        }
    }
}
