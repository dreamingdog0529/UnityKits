using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using UnityKits.Foundation.Threading;

namespace UnityKits.Foundation.Tests
{
    [TestFixture]
    public sealed class ReusableCancellationTokenSourceTests
    {
        [Test]
        public void InitialStateIsUncanceledAndGenerationZero()
        {
            using var source = new ReusableCancellationTokenSource();

            Assert.That(source.IsCancellationRequested, Is.False);
            Assert.That(source.Token.IsCancellationRequested, Is.False);
            Assert.That(source.Generation, Is.EqualTo(0));
        }

        [Test]
        public void CancelReturnsSelfAndCancelsCurrentToken()
        {
            using var source = new ReusableCancellationTokenSource();
            var token = source.Token;

            var returned = source.Cancel();

            Assert.That(returned, Is.SameAs(source));
            Assert.That(source.IsCancellationRequested, Is.True);
            Assert.That(token.IsCancellationRequested, Is.True);
        }

        [Test]
        public void ResetAfterCancelHandsOutFreshTokenAndIncrementsGeneration()
        {
            using var source = new ReusableCancellationTokenSource();
            var oldToken = source.Token;
            var observed = new List<CancellationToken>();
            source.GenerationChanged += t => observed.Add(t);

            var returned = source.Cancel().Reset();
            var newToken = source.Token;

            Assert.That(returned, Is.SameAs(source));
            Assert.That(source.Generation, Is.EqualTo(1));
            Assert.That(source.IsCancellationRequested, Is.False);
            Assert.That(newToken.IsCancellationRequested, Is.False);
            Assert.That(newToken, Is.Not.EqualTo(oldToken));
            Assert.That(oldToken.IsCancellationRequested, Is.True);
            Assert.That(observed, Is.EqualTo(new[] { newToken }));
        }

        [Test]
        public void ResetWithoutCancelKeepsSameTokenAndGeneration()
        {
            using var source = new ReusableCancellationTokenSource();
            var token = source.Token;
            var changed = false;
            source.GenerationChanged += _ => changed = true;

            source.Reset();

            Assert.That(source.Token, Is.EqualTo(token));
            Assert.That(source.Generation, Is.EqualTo(0));
            Assert.That(changed, Is.False);
        }

        [Test]
        public void CancelAndResetAtomicallySwapsCancelsOldAndNotifies()
        {
            using var source = new ReusableCancellationTokenSource();
            var oldToken = source.Token;
            var callbackSawFreshToken = false;
            var observed = new List<CancellationToken>();
            source.GenerationChanged += t => observed.Add(t);

            using var registration = oldToken.Register(() =>
            {
                callbackSawFreshToken =
                    !source.IsCancellationRequested && source.Token != oldToken && source.Generation == 1;
            });

            var nextToken = source.CancelAndReset();

            Assert.That(oldToken.IsCancellationRequested, Is.True);
            Assert.Throws<OperationCanceledException>(() => oldToken.ThrowIfCancellationRequested());
            Assert.That(nextToken.IsCancellationRequested, Is.False);
            Assert.That(nextToken, Is.EqualTo(source.Token));
            Assert.That(nextToken, Is.Not.EqualTo(oldToken));
            Assert.That(source.Generation, Is.EqualTo(1));
            Assert.That(callbackSawFreshToken, Is.True);
            Assert.That(observed, Is.EqualTo(new[] { nextToken }));
        }

        [Test]
        public void CancelAfterTimeSpanReturnsSelfAndCancels()
        {
            using var source = new ReusableCancellationTokenSource();

            var returned = source.CancelAfter(TimeSpan.FromMilliseconds(20));

            Assert.That(returned, Is.SameAs(source));
            var canceled = SpinWait.SpinUntil(() => source.IsCancellationRequested, TimeSpan.FromSeconds(5));
            Assert.That(canceled, Is.True);
        }

        [Test]
        public void CancelAfterMillisecondsReturnsSelfAndCancels()
        {
            using var source = new ReusableCancellationTokenSource();

            var returned = source.CancelAfter(20);

            Assert.That(returned, Is.SameAs(source));
            var canceled = SpinWait.SpinUntil(() => source.IsCancellationRequested, TimeSpan.FromSeconds(5));
            Assert.That(canceled, Is.True);
        }

        [Test]
        public void CancelAfterDoesNotLeakIntoNextGeneration()
        {
            using var source = new ReusableCancellationTokenSource();
            source.CancelAfter(TimeSpan.FromMilliseconds(20));
            Assert.That(SpinWait.SpinUntil(() => source.IsCancellationRequested, TimeSpan.FromSeconds(5)), Is.True);

            source.Reset();
            Thread.Sleep(100);

            Assert.That(source.IsCancellationRequested, Is.False);
        }

        [Test]
        public void PendingCancelAfterTimerDoesNotLeakAfterCancelAndReset()
        {
            using var source = new ReusableCancellationTokenSource();
            source.CancelAfter(100);

            var nextToken = source.CancelAndReset();
            Thread.Sleep(250);

            Assert.That(nextToken.IsCancellationRequested, Is.False);
            Assert.That(source.IsCancellationRequested, Is.False);
        }

        [Test]
        public void CreateLinkedSourceCancelsWhenEitherTokenCancels()
        {
            using var source = new ReusableCancellationTokenSource();
            using var external = new CancellationTokenSource();
            using var linked = source.CreateLinkedSource(external.Token);

            Assert.That(linked.IsCancellationRequested, Is.False);

            external.Cancel();
            Assert.That(linked.IsCancellationRequested, Is.True);
            Assert.That(source.IsCancellationRequested, Is.False);
        }

        [Test]
        public void CreateLinkedSourceWithParamsCancelsOnSourceCancel()
        {
            using var source = new ReusableCancellationTokenSource();
            using var externalA = new CancellationTokenSource();
            using var externalB = new CancellationTokenSource();
            using var linked = source.CreateLinkedSource(externalA.Token, externalB.Token);

            source.Cancel();

            Assert.That(linked.IsCancellationRequested, Is.True);
            Assert.Throws<ArgumentNullException>(() => source.CreateLinkedSource((CancellationToken[])null!));
        }

        [Test]
        public void CancelCallbackCanUseSourceWithoutDeadlock()
        {
            using var source = new ReusableCancellationTokenSource();
            using var workerDone = new ManualResetEventSlim(false);
            var callbackObservedWorkerDone = false;

            using var registration = source.Token.Register(() =>
            {
                var worker = new Thread(() =>
                {
                    _ = source.Token;
                    _ = source.IsCancellationRequested;
                    _ = source.Generation;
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
        public void ResetReleasesPreviousGenerationForGarbageCollection()
        {
            using var source = new ReusableCancellationTokenSource();
            WeakReference CreateAndRetire()
            {
                var sentinel = new object();
                source.Token.Register(() => GC.KeepAlive(sentinel));
                source.CancelAndReset();
                return new WeakReference(sentinel);
            }

            var weak = CreateAndRetire();
            for (var i = 0; i < 5 && weak.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            Assert.That(weak.IsAlive, Is.False);
        }

        [Test]
        public void DisposeDoesNotCancelCurrentToken()
        {
            var source = new ReusableCancellationTokenSource();
            var token = source.Token;

            source.Dispose();

            Assert.That(token.IsCancellationRequested, Is.False);
        }

        [Test]
        public void UseAfterDisposeThrows()
        {
            var source = new ReusableCancellationTokenSource();
            source.Dispose();

            Assert.Throws<ObjectDisposedException>(() => _ = source.Token);
            Assert.Throws<ObjectDisposedException>(() => _ = source.IsCancellationRequested);
            Assert.Throws<ObjectDisposedException>(() => _ = source.Generation);
            Assert.Throws<ObjectDisposedException>(() => source.Cancel());
            Assert.Throws<ObjectDisposedException>(() => source.CancelAfter(TimeSpan.FromMilliseconds(10)));
            Assert.Throws<ObjectDisposedException>(() => source.CancelAfter(10));
            Assert.Throws<ObjectDisposedException>(() => source.Reset());
            Assert.Throws<ObjectDisposedException>(() => source.CancelAndReset());
            Assert.Throws<ObjectDisposedException>(() => source.CreateLinkedSource(CancellationToken.None));
            Assert.DoesNotThrow(() => source.Dispose());
        }
    }
}
