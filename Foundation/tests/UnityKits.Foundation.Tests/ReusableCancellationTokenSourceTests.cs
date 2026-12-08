using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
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
        public void CancelCancelsCurrentToken()
        {
            using var source = new ReusableCancellationTokenSource();
            var token = source.Token;

            source.Cancel();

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

            source.Cancel();
            source.Reset();
            var newToken = source.Token;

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
        public void CancelAfterTimeSpanCancels()
        {
            using var source = new ReusableCancellationTokenSource();

            source.CancelAfter(TimeSpan.FromMilliseconds(20));

            var canceled = SpinWait.SpinUntil(() => source.IsCancellationRequested, TimeSpan.FromSeconds(5));
            Assert.That(canceled, Is.True);
        }

        [Test]
        public void CancelAfterMillisecondsCancels()
        {
            using var source = new ReusableCancellationTokenSource();

            source.CancelAfter(20);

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
            Assert.That(
                SpinWait.SpinUntil(() => source.IsCancellationRequested, TimeSpan.FromMilliseconds(60)),
                Is.False
            );
            Assert.That(source.IsCancellationRequested, Is.False);
        }

        [Test]
        public void PendingCancelAfterTimerDoesNotLeakAfterCancelAndReset()
        {
            using var source = new ReusableCancellationTokenSource();
            source.CancelAfter(60);
            Assert.That(source.IsCancellationRequested, Is.False);

            var nextToken = source.CancelAndReset();
            Assert.That(
                SpinWait.SpinUntil(() => nextToken.IsCancellationRequested, TimeSpan.FromMilliseconds(120)),
                Is.False
            );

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

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference RegisterAndRetireWithCancelAndReset(ReusableCancellationTokenSource source)
        {
            var sentinel = new object();
            source.Token.Register(() => GC.KeepAlive(sentinel));
            source.CancelAndReset();
            return new WeakReference(sentinel);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference RegisterAndRetireWithCancelThenReset(ReusableCancellationTokenSource source)
        {
            var sentinel = new object();
            source.Token.Register(() => GC.KeepAlive(sentinel));
            source.Cancel();
            source.Reset();
            return new WeakReference(sentinel);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference SubscribeGenerationChangedTarget(ReusableCancellationTokenSource source)
        {
            var sentinel = new object();
            source.GenerationChanged += _ => GC.KeepAlive(sentinel);
            return new WeakReference(sentinel);
        }

        private static void CollectUntilDead(WeakReference weak)
        {
            for (var i = 0; i < 5 && weak.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }
        }

        [Test]
        public void ResetReleasesPreviousGenerationForGarbageCollection()
        {
            using var source = new ReusableCancellationTokenSource();

            var weakCancelAndReset = RegisterAndRetireWithCancelAndReset(source);
            CollectUntilDead(weakCancelAndReset);
            Assert.That(weakCancelAndReset.IsAlive, Is.False);

            var weakCancelThenReset = RegisterAndRetireWithCancelThenReset(source);
            CollectUntilDead(weakCancelThenReset);
            Assert.That(weakCancelThenReset.IsAlive, Is.False);

            GC.KeepAlive(source);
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
            Action<CancellationToken> handler = _ => { };
            source.GenerationChanged += handler;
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
            Assert.Throws<ObjectDisposedException>(() =>
                source.CreateLinkedSource(CancellationToken.None, CancellationToken.None)
            );
            Assert.Throws<ObjectDisposedException>(() => source.CreateLinkedSource(Array.Empty<CancellationToken>()));
            Assert.Throws<ObjectDisposedException>(() => source.GenerationChanged += _ => { });
            Assert.DoesNotThrow(() => source.GenerationChanged -= handler);
            Assert.DoesNotThrow(() => source.Dispose());
        }

        [Test]
        public void DisposeReleasesGenerationChangedSubscribersForGarbageCollection()
        {
            var source = new ReusableCancellationTokenSource();
            var weak = SubscribeGenerationChangedTarget(source);

            source.Dispose();
            CollectUntilDead(weak);

            Assert.That(weak.IsAlive, Is.False);
            GC.KeepAlive(source);
        }

        [Test]
        public void CancelAndResetNotifiesGenerationChangedEvenWhenOldCallbackThrows()
        {
            using var source = new ReusableCancellationTokenSource();
            var oldToken = source.Token;
            var observed = new List<CancellationToken>();
            source.GenerationChanged += t => observed.Add(t);

            using var registration = oldToken.Register(() =>
                throw new InvalidOperationException("old callback failed")
            );

            var thrown = Assert.Throws<AggregateException>(() => source.CancelAndReset());
            Assert.That(thrown!.InnerExceptions.Count, Is.EqualTo(1));
            Assert.That(thrown.InnerExceptions[0], Is.TypeOf<InvalidOperationException>());
            Assert.That(thrown.InnerExceptions[0].Message, Is.EqualTo("old callback failed"));

            Assert.That(source.Generation, Is.EqualTo(1));
            Assert.That(source.IsCancellationRequested, Is.False);
            Assert.That(observed.Count, Is.EqualTo(1));
            Assert.That(observed[0], Is.EqualTo(source.Token));
        }

        [Test]
        public void ConcurrentCancelAndResetPreservesGenerationOrderAndCancelsAllOldTokens()
        {
            const int threadCount = 4;
            const int resetsPerThread = 50;
            const int expectedGenerations = threadCount * resetsPerThread;

            using var source = new ReusableCancellationTokenSource();
            var initialToken = source.Token;
            var issuedTokens = new List<CancellationToken>(expectedGenerations);
            var issuedLock = new object();
            var observed = new List<(CancellationToken Token, long GenerationAtNotification)>();
            var observedLock = new object();

            source.GenerationChanged += token =>
            {
                lock (observedLock)
                {
                    observed.Add((token, source.Generation));
                }
            };

            using var startGate = new Barrier(threadCount);
            var tasks = new Task[threadCount];
            for (var t = 0; t < threadCount; t++)
            {
                tasks[t] = Task.Run(() =>
                {
                    startGate.SignalAndWait();
                    for (var i = 0; i < resetsPerThread; i++)
                    {
                        var next = source.CancelAndReset();
                        lock (issuedLock)
                        {
                            issuedTokens.Add(next);
                        }
                    }
                });
            }

            Assert.That(Task.WaitAll(tasks, TimeSpan.FromSeconds(15)), Is.True);

            var finalToken = source.Token;
            Assert.That(source.Generation, Is.EqualTo(expectedGenerations));
            Assert.That(initialToken.IsCancellationRequested, Is.True);
            Assert.That(finalToken.IsCancellationRequested, Is.False);

            lock (issuedLock)
            {
                Assert.That(issuedTokens.Count, Is.EqualTo(expectedGenerations));
                var uncanceledCount = 0;
                foreach (var token in issuedTokens)
                {
                    if (token == finalToken)
                    {
                        Assert.That(token.IsCancellationRequested, Is.False);
                        uncanceledCount++;
                    }
                    else
                    {
                        Assert.That(token.IsCancellationRequested, Is.True);
                    }
                }

                Assert.That(uncanceledCount, Is.EqualTo(1));
            }

            lock (observedLock)
            {
                Assert.That(observed.Count, Is.GreaterThanOrEqualTo(1));
                Assert.That(observed.Count, Is.LessThanOrEqualTo(expectedGenerations));
                Assert.That(observed[observed.Count - 1].Token, Is.EqualTo(finalToken));

                var seen = new HashSet<CancellationToken> { initialToken };
                var previousGen = 0L;
                for (var i = 0; i < observed.Count; i++)
                {
                    var (token, genAtNotification) = observed[i];
                    Assert.That(genAtNotification, Is.GreaterThanOrEqualTo(previousGen));
                    previousGen = genAtNotification;
                    Assert.That(seen.Add(token), Is.True);

                    if (i < observed.Count - 1)
                    {
                        Assert.That(token.IsCancellationRequested, Is.True);
                    }
                }
            }
        }

        [Test]
        public void CancelAfterBoundaryValuesBehaveAsExpected()
        {
            using var source = new ReusableCancellationTokenSource();

            Assert.Throws<ArgumentOutOfRangeException>(() => source.CancelAfter(-2));
            Assert.Throws<ArgumentOutOfRangeException>(() => source.CancelAfter(TimeSpan.FromMilliseconds(-2)));

            source.CancelAfter(50);
            source.CancelAfter(Timeout.Infinite);
            Assert.That(
                SpinWait.SpinUntil(() => source.IsCancellationRequested, TimeSpan.FromMilliseconds(110)),
                Is.False
            );
            Assert.That(source.IsCancellationRequested, Is.False);

            source.CancelAfter(50);
            source.CancelAfter(Timeout.InfiniteTimeSpan);
            Assert.That(
                SpinWait.SpinUntil(() => source.IsCancellationRequested, TimeSpan.FromMilliseconds(110)),
                Is.False
            );
            Assert.That(source.IsCancellationRequested, Is.False);

            source.CancelAfter(0);
            Assert.That(SpinWait.SpinUntil(() => source.IsCancellationRequested, TimeSpan.FromSeconds(5)), Is.True);

            source.Reset();
            source.CancelAfter(TimeSpan.Zero);
            Assert.That(SpinWait.SpinUntil(() => source.IsCancellationRequested, TimeSpan.FromSeconds(5)), Is.True);
        }

        [Test]
        public void ConcurrentCancelAfterAndCancelAndResetRemainsConsistent()
        {
            const int iterations = 100;
            using var source = new ReusableCancellationTokenSource();
            using var startGate = new Barrier(2);

            var timerTask = Task.Run(() =>
            {
                startGate.SignalAndWait();
                for (var i = 0; i < iterations; i++)
                {
                    source.CancelAfter(i % 2 == 0 ? 1 : Timeout.Infinite);
                }
            });

            var resetTask = Task.Run(() =>
            {
                startGate.SignalAndWait();
                for (var i = 0; i < iterations; i++)
                {
                    _ = source.CancelAndReset();
                }
            });

            Assert.That(Task.WaitAll(new[] { timerTask, resetTask }, TimeSpan.FromSeconds(15)), Is.True);

            var finalToken = source.CancelAndReset();
            Assert.That(finalToken.IsCancellationRequested, Is.False);
            Assert.That(source.IsCancellationRequested, Is.False);
        }

        [Test]
        public void CreateLinkedSourceSingleOverloadSupportsBidirectionalCancelAndGenerationSwap()
        {
            using var source = new ReusableCancellationTokenSource();
            using var external = new CancellationTokenSource();

            using (var linked = source.CreateLinkedSource(external.Token))
            {
                source.Cancel();
                Assert.That(linked.IsCancellationRequested, Is.True);
                Assert.That(external.IsCancellationRequested, Is.False);
            }

            source.Reset();

            using (var linked = source.CreateLinkedSource(external.Token))
            {
                var nextToken = source.CancelAndReset();
                Assert.That(linked.IsCancellationRequested, Is.True);
                Assert.That(nextToken.IsCancellationRequested, Is.False);
            }
        }

        [Test]
        public void CreateLinkedSourceParamsOverloadSupportsExternalCancelAndGenerationSwap()
        {
            using var source = new ReusableCancellationTokenSource();
            using var externalA = new CancellationTokenSource();
            using var externalB = new CancellationTokenSource();

            using (var linked = source.CreateLinkedSource(externalA.Token, externalB.Token))
            {
                externalB.Cancel();
                Assert.That(linked.IsCancellationRequested, Is.True);
                Assert.That(source.IsCancellationRequested, Is.False);
            }

            using var externalC = new CancellationTokenSource();
            using (var linked = source.CreateLinkedSource(externalC.Token, CancellationToken.None))
            {
                var nextToken = source.CancelAndReset();
                Assert.That(linked.IsCancellationRequested, Is.True);
                Assert.That(nextToken.IsCancellationRequested, Is.False);
            }
        }

        [Test]
        public void CreateLinkedSourceEmptyArrayTracksCurrentGenerationOnly()
        {
            using var source = new ReusableCancellationTokenSource();

            using (var linked = source.CreateLinkedSource(Array.Empty<CancellationToken>()))
            {
                Assert.That(linked.IsCancellationRequested, Is.False);
                source.Cancel();
                Assert.That(linked.IsCancellationRequested, Is.True);
            }

            source.Reset();

            using (var linked = source.CreateLinkedSource(Array.Empty<CancellationToken>()))
            {
                Assert.That(linked.IsCancellationRequested, Is.False);
                var nextToken = source.CancelAndReset();
                Assert.That(linked.IsCancellationRequested, Is.True);
                Assert.That(nextToken.IsCancellationRequested, Is.False);
            }
        }
    }
}
