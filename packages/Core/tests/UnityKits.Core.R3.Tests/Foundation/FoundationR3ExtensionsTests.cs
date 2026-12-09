using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityKits.Foundation.Progress;
using UnityKits.Foundation.Threading;

namespace UnityKits.Foundation.R3.Tests
{
    [TestFixture]
    public sealed class FoundationR3ExtensionsTests
    {
        private const float Tolerance = 1e-6f;

        [Test]
        public void ObserveProgressReplaysCurrentAndEmitsUpdates()
        {
            var progress = new CompositeProgress();
            var child = progress.CreateChild();
            child.Report(0.25f);

            var received = new List<float>();
            using var sub = progress.ObserveProgress().Subscribe(v => received.Add(v));

            child.Report(0.75f);
            sub.Dispose();
            child.Report(1f);

            Assert.That(received.Count, Is.EqualTo(2));
            Assert.That(received[0], Is.EqualTo(0.25f).Within(Tolerance));
            Assert.That(received[1], Is.EqualTo(0.75f).Within(Tolerance));
        }

        [Test]
        public void ObserveProgressWithoutReplaySkipsInitialValue()
        {
            var progress = new CompositeProgress();
            var child = progress.CreateChild();
            child.Report(0.5f);

            var received = new List<float>();
            using var sub = progress.ObserveProgress(replayCurrent: false).Subscribe(v => received.Add(v));

            Assert.That(received.Count, Is.EqualTo(0));

            child.Report(1f);
            Assert.That(received.Count, Is.EqualTo(1));
            Assert.That(received[0], Is.EqualTo(1f).Within(Tolerance));
        }

        [Test]
        public void ObserveProgressNullThrows()
        {
            Assert.Throws<ArgumentNullException>(() => ((CompositeProgress)null!).ObserveProgress());
        }

        [Test]
        public void ObserveGenerationReplaysCurrentAndEmitsNewGenerations()
        {
            using var source = new ReusableCancellationTokenSource();
            var initial = source.Token;
            var received = new List<CancellationToken>();

            using var sub = source.ObserveGeneration().Subscribe(t => received.Add(t));

            var second = source.CancelAndReset();
            source.Cancel();
            source.Reset();
            var third = source.Token;

            sub.Dispose();
            _ = source.CancelAndReset();

            Assert.That(received, Is.EqualTo(new[] { initial, second, third }));
        }

        [Test]
        public void ObserveGenerationWithoutReplaySkipsInitialToken()
        {
            using var source = new ReusableCancellationTokenSource();
            var received = new List<CancellationToken>();

            using var sub = source.ObserveGeneration(replayCurrent: false).Subscribe(t => received.Add(t));

            Assert.That(received.Count, Is.EqualTo(0));

            var next = source.CancelAndReset();
            Assert.That(received, Is.EqualTo(new[] { next }));
        }

        [Test]
        public void ObserveGenerationNullThrows()
        {
            Assert.Throws<ArgumentNullException>(() => ((ReusableCancellationTokenSource)null!).ObserveGeneration());
        }

        [Test]
        public void ObserveProgressReentrantReportDuringInitialReplayIsNotLost()
        {
            var progress = new CompositeProgress();
            var child = progress.CreateChild();
            child.Report(0.25f);

            var received = new List<float>();
            var reentered = false;

            using var sub = progress
                .ObserveProgress(replayCurrent: true)
                .Subscribe(v =>
                {
                    received.Add(v);
                    if (!reentered)
                    {
                        reentered = true;
                        child.Report(0.75f);
                    }
                });

            Assert.That(received.Count, Is.EqualTo(2));
            Assert.That(received[0], Is.EqualTo(0.25f).Within(Tolerance));
            Assert.That(received[1], Is.EqualTo(0.75f).Within(Tolerance));
        }

        [Test]
        public void ObserveGenerationReentrantCancelAndResetDuringInitialReplayIsNotLost()
        {
            using var source = new ReusableCancellationTokenSource();
            var initial = source.Token;
            CancellationToken? next = null;

            var received = new List<CancellationToken>();
            var reentered = false;

            using var sub = source
                .ObserveGeneration(replayCurrent: true)
                .Subscribe(t =>
                {
                    received.Add(t);
                    if (!reentered)
                    {
                        reentered = true;
                        next = source.CancelAndReset();
                    }
                });

            Assert.That(next.HasValue, Is.True);
            Assert.That(received, Is.EqualTo(new[] { initial, next!.Value }));
        }

        [Test]
        public void ObserveProgressConcurrentSubscribeAndReportDoesNotLoseOrRewind()
        {
            const int iterations = 20;
            const int updates = 100;

            for (var iter = 0; iter < iterations; iter++)
            {
                var progress = new CompositeProgress();
                var child = progress.CreateChild();
                var received = new List<float>();
                var receivedLock = new object();
                IDisposable? subscription = null;

                using var startGate = new Barrier(2);

                var writer = Task.Run(() =>
                {
                    startGate.SignalAndWait();
                    for (var i = 1; i <= updates; i++)
                    {
                        child.Report(i / (float)updates);
                    }
                });

                var subscriber = Task.Run(() =>
                {
                    startGate.SignalAndWait();
                    subscription = progress
                        .ObserveProgress(replayCurrent: true)
                        .Subscribe(v =>
                        {
                            lock (receivedLock)
                            {
                                received.Add(v);
                            }
                        });
                });

                Assert.That(Task.WaitAll(new[] { writer, subscriber }, TimeSpan.FromSeconds(10)), Is.True);
                subscription!.Dispose();

                lock (receivedLock)
                {
                    Assert.That(received.Count, Is.GreaterThanOrEqualTo(1));
                    Assert.That(received[received.Count - 1], Is.EqualTo(1f).Within(Tolerance));
                    for (var i = 1; i < received.Count; i++)
                    {
                        Assert.That(received[i], Is.GreaterThanOrEqualTo(received[i - 1] - Tolerance));
                    }
                }
            }
        }

        [Test]
        public void ObserveGenerationConcurrentSubscribeAndCancelAndResetDoesNotLoseOrReorder()
        {
            const int iterations = 20;
            const int updates = 60;

            for (var iter = 0; iter < iterations; iter++)
            {
                using var source = new ReusableCancellationTokenSource();
                var tokenGenerations = new Dictionary<CancellationToken, int> { [source.Token] = 0 };
                var mapLock = new object();
                var received = new List<CancellationToken>();
                var receivedLock = new object();
                IDisposable? subscription = null;

                using var startGate = new Barrier(2);

                var writer = Task.Run(() =>
                {
                    startGate.SignalAndWait();
                    for (var i = 1; i <= updates; i++)
                    {
                        var next = source.CancelAndReset();
                        lock (mapLock)
                        {
                            tokenGenerations[next] = i;
                        }
                    }
                });

                var subscriber = Task.Run(() =>
                {
                    startGate.SignalAndWait();
                    subscription = source
                        .ObserveGeneration(replayCurrent: true)
                        .Subscribe(t =>
                        {
                            lock (receivedLock)
                            {
                                received.Add(t);
                            }
                        });
                });

                Assert.That(Task.WaitAll(new[] { writer, subscriber }, TimeSpan.FromSeconds(10)), Is.True);
                subscription!.Dispose();

                var finalToken = source.Token;
                lock (receivedLock)
                {
                    Assert.That(received.Count, Is.GreaterThanOrEqualTo(1));
                    Assert.That(received[received.Count - 1], Is.EqualTo(finalToken));

                    var previousGen = -1;
                    for (var i = 0; i < received.Count; i++)
                    {
                        int gen;
                        lock (mapLock)
                        {
                            gen = tokenGenerations[received[i]];
                        }

                        Assert.That(
                            gen,
                            Is.GreaterThanOrEqualTo(previousGen),
                            $"Generation order reversed at index {i}: {previousGen} -> {gen}"
                        );
                        previousGen = gen;

                        if (i < received.Count - 1 && received[i] != finalToken)
                        {
                            Assert.That(received[i].IsCancellationRequested, Is.True);
                        }
                    }
                }
            }
        }

        [Test]
        public void ObserveProgressTakeOneCompletesSynchronouslyOnReplayAndIgnoresLaterUpdates()
        {
            var progress = new CompositeProgress();
            var child = progress.CreateChild();
            child.Report(0.3f);

            var received = new List<float>();
            var completed = false;

            using var sub = progress
                .ObserveProgress(replayCurrent: true)
                .Take(1)
                .Subscribe(v => received.Add(v), _ => completed = true);

            child.Report(0.9f);

            Assert.That(completed, Is.True);
            Assert.That(received.Count, Is.EqualTo(1));
            Assert.That(received[0], Is.EqualTo(0.3f).Within(Tolerance));
        }

        [Test]
        public void ObserveGenerationTakeOneCompletesSynchronouslyOnReplayAndIgnoresLaterUpdates()
        {
            using var source = new ReusableCancellationTokenSource();
            var initial = source.Token;

            var received = new List<CancellationToken>();
            var completed = false;

            using var sub = source
                .ObserveGeneration(replayCurrent: true)
                .Take(1)
                .Subscribe(t => received.Add(t), _ => completed = true);

            _ = source.CancelAndReset();

            Assert.That(completed, Is.True);
            Assert.That(received, Is.EqualTo(new[] { initial }));
        }

        [Test]
        public void SubscriptionDisposeStopsNotificationsAndIsIdempotent()
        {
            var progress = new CompositeProgress();
            var child = progress.CreateChild();
            var progressValues = new List<float>();

            var progressSub = progress.ObserveProgress(replayCurrent: false).Subscribe(v => progressValues.Add(v));
            child.Report(0.4f);
            progressSub.Dispose();
            Assert.DoesNotThrow(() => progressSub.Dispose());
            child.Report(0.8f);

            Assert.That(progressValues.Count, Is.EqualTo(1));
            Assert.That(progressValues[0], Is.EqualTo(0.4f).Within(Tolerance));

            using var source = new ReusableCancellationTokenSource();
            var tokens = new List<CancellationToken>();

            var generationSub = source.ObserveGeneration(replayCurrent: false).Subscribe(t => tokens.Add(t));
            var firstNext = source.CancelAndReset();
            generationSub.Dispose();
            Assert.DoesNotThrow(() => generationSub.Dispose());
            _ = source.CancelAndReset();

            Assert.That(tokens, Is.EqualTo(new[] { firstNext }));
        }

        [Test]
        public void ObserveGenerationWithoutReplayOnDisposedSourceThrowsObjectDisposedException()
        {
            var source = new ReusableCancellationTokenSource();
            source.Dispose();

            Assert.Throws<ObjectDisposedException>(() =>
                _ = source.ObserveGeneration(replayCurrent: false).Subscribe(_ => { })
            );
            Assert.Throws<ObjectDisposedException>(() =>
                _ = source.ObserveGeneration(replayCurrent: true).Subscribe(_ => { })
            );
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference SubscribeAndDisposeProgressObserver(CompositeProgress progress)
        {
            var sentinel = new object();
            var sub = progress.ObserveProgress(replayCurrent: false).Subscribe(_ => GC.KeepAlive(sentinel));
            sub.Dispose();
            return new WeakReference(sentinel);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference SubscribeAndDisposeGenerationObserver(ReusableCancellationTokenSource source)
        {
            var sentinel = new object();
            var sub = source.ObserveGeneration(replayCurrent: false).Subscribe(_ => GC.KeepAlive(sentinel));
            sub.Dispose();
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
        public void DisposedSubscriptionReleasesCapturedObserverTargetForGarbageCollection()
        {
            var progress = new CompositeProgress();
            var progressWeak = SubscribeAndDisposeProgressObserver(progress);
            CollectUntilDead(progressWeak);
            Assert.That(progressWeak.IsAlive, Is.False);
            GC.KeepAlive(progress);

            using var source = new ReusableCancellationTokenSource();
            var generationWeak = SubscribeAndDisposeGenerationObserver(source);
            CollectUntilDead(generationWeak);
            Assert.That(generationWeak.IsAlive, Is.False);
            GC.KeepAlive(source);
        }

        [Test]
        public void FoundationR3AssemblyExposesOnlyDesignPublicTypes()
        {
            var exportedTypes = typeof(CompositeProgressR3Extensions)
                .Assembly.GetExportedTypes()
                .Where(t =>
                    t.Namespace is not null && t.Namespace.StartsWith("UnityKits.Foundation", StringComparison.Ordinal)
                )
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .ToArray();

            Assert.That(
                exportedTypes,
                Is.EqualTo(
                    new[] { typeof(CompositeProgressR3Extensions), typeof(ReusableCancellationTokenSourceR3Extensions) }
                )
            );
        }
    }
}
