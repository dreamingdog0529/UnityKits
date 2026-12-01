using System;
using System.Threading;
using Foundation.Threading;
using NUnit.Framework;

namespace Foundation.Tests
{
    [TestFixture]
    public class ReusableCancellationTokenSourceTests
    {
        [Test]
        public void TokenIsNotCancelledInitially()
        {
            using var source = new ReusableCancellationTokenSource();

            Assert.That(source.IsCancellationRequested, Is.False);
            Assert.That(source.Token.IsCancellationRequested, Is.False);
        }

        [Test]
        public void CancelCancelsTheCurrentToken()
        {
            using var source = new ReusableCancellationTokenSource();
            CancellationToken token = source.Token;

            source.Cancel();

            Assert.That(source.IsCancellationRequested, Is.True);
            Assert.That(token.IsCancellationRequested, Is.True);
        }

        [Test]
        public void ResetAfterCancelHandsOutAFreshTokenAndOldTokenStaysCancelled()
        {
            using var source = new ReusableCancellationTokenSource();
            CancellationToken oldToken = source.Token;
            source.Cancel();

            source.Reset();
            CancellationToken newToken = source.Token;

            Assert.That(source.IsCancellationRequested, Is.False);
            Assert.That(newToken.IsCancellationRequested, Is.False);
            Assert.That(newToken, Is.Not.EqualTo(oldToken));
            Assert.That(oldToken.IsCancellationRequested, Is.True);
        }

        [Test]
        public void ResetWithoutCancelKeepsTheSameToken()
        {
            using var source = new ReusableCancellationTokenSource();
            CancellationToken token = source.Token;

            source.Reset();

            Assert.That(source.Token, Is.EqualTo(token));
            Assert.That(source.Token.IsCancellationRequested, Is.False);
        }

        [Test]
        public void CancelAfterCancelsTheCurrentGeneration()
        {
            using var source = new ReusableCancellationTokenSource();

            source.CancelAfter(TimeSpan.FromMilliseconds(20));

            bool cancelled = SpinWait.SpinUntil(
                () => source.IsCancellationRequested,
                TimeSpan.FromSeconds(5)
            );
            Assert.That(cancelled, Is.True);
        }

        [Test]
        public void CancelAfterDoesNotLeakIntoTheNextGeneration()
        {
            using var source = new ReusableCancellationTokenSource();
            source.CancelAfter(TimeSpan.FromMilliseconds(20));
            Assert.That(
                SpinWait.SpinUntil(() => source.IsCancellationRequested, TimeSpan.FromSeconds(5)),
                Is.True
            );

            source.Reset();
            Thread.Sleep(100);

            Assert.That(source.IsCancellationRequested, Is.False);
        }

        [Test]
        public void PendingCancelAfterTimerDoesNotLeakIntoTheNextGeneration()
        {
            using var source = new ReusableCancellationTokenSource();
            source.CancelAfter(TimeSpan.FromMilliseconds(300));

            // タイマーがまだ発火していないうちにキャンセルして世代を差し替える。
            source.Cancel();
            source.Reset();

            Thread.Sleep(700);

            Assert.That(source.IsCancellationRequested, Is.False);
        }

        [Test]
        public void CancelCallbackCanUseTheSourceWithoutDeadlock()
        {
            using var source = new ReusableCancellationTokenSource();
            using var workerDone = new ManualResetEventSlim(false);
            bool callbackObservedWorkerDone = false;

            using CancellationTokenRegistration registration = source.Token.Register(() =>
            {
                // 別スレッドを起こし、そのスレッドがこのソースを読み終えるまで待つ。
                // キャンセルがロックの中でコールバックを実行すると、読み手が
                // ロック待ちになり、ここはタイムアウトする。
                var worker = new Thread(() =>
                {
                    _ = source.Token;
                    _ = source.IsCancellationRequested;
                    workerDone.Set();
                });
                worker.Start();
                workerDone.Wait(TimeSpan.FromSeconds(5));
                callbackObservedWorkerDone = workerDone.IsSet;
            });

            var canceller = new Thread(() => source.Cancel());
            canceller.Start();

            Assert.That(canceller.Join(TimeSpan.FromSeconds(15)), Is.True);
            Assert.That(callbackObservedWorkerDone, Is.True);
        }

        [Test]
        public void UseAfterDisposeThrows()
        {
            var source = new ReusableCancellationTokenSource();
            source.Dispose();

            Assert.Throws<ObjectDisposedException>(() => _ = source.Token);
            Assert.Throws<ObjectDisposedException>(() => source.Cancel());
            Assert.Throws<ObjectDisposedException>(() => source.Reset());
            Assert.Throws<ObjectDisposedException>(() => _ = source.IsCancellationRequested);
        }

        [Test]
        public void DoubleDisposeIsSafe()
        {
            var source = new ReusableCancellationTokenSource();

            source.Dispose();
            Assert.DoesNotThrow(() => source.Dispose());
        }

        [Test]
        public void CancelIsIdempotentAcrossResetCycles()
        {
            using var source = new ReusableCancellationTokenSource();

            for (int i = 0; i < 3; i++)
            {
                source.Cancel();
                Assert.That(source.IsCancellationRequested, Is.True);
                source.Reset();
                Assert.That(source.IsCancellationRequested, Is.False);
            }
        }
    }
}
