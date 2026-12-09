using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using R3;

namespace UnityKits.Logging.R3.Tests
{
    public sealed class LoggingR3ExtensionsTests
    {
        private static readonly string[] _expectedMessages = { "first", "second" };
        private static readonly string[] _expectedSingleMessage = { "first" };
        private static readonly LogLevel[] _expectedReplayedLevels = { LogLevel.Warning, LogLevel.Error };
        private static readonly LogLevel[] _expectedLiveLevels = { LogLevel.Error };

        private static LogEntry Entry(string message) =>
            new(DateTimeOffset.UnixEpoch, LogLevel.Information, "Example", message);

        [Test]
        public void ObserveAdded_ReceivesEntriesUntilDisposed()
        {
            var buffer = new LogBuffer();
            var received = new List<string>();

            var subscription = buffer.ObserveAdded().Subscribe(entry => received.Add(entry.Message));
            buffer.Add(Entry("first"));
            buffer.Add(Entry("second"));

            subscription.Dispose();
            subscription.Dispose();
            buffer.Add(Entry("third"));

            Assert.That(received, Is.EqualTo(_expectedMessages));
        }

        [Test]
        public void ObserveCleared_ReceivesEventsUntilDisposed()
        {
            var buffer = new LogBuffer();
            var count = 0;

            var subscription = buffer.ObserveCleared().Subscribe(_ => count++);
            buffer.Clear();

            subscription.Dispose();
            subscription.Dispose();
            buffer.Clear();

            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void ObserveMinimumLevel_RespectsReplayCurrentAndUnsubscribes()
        {
            var filter = new LogLevelFilter(LogLevel.Warning);
            var replayed = new List<LogLevel>();
            var liveOnly = new List<LogLevel>();

            using (filter.ObserveMinimumLevel().Subscribe(replayed.Add))
            using (filter.ObserveMinimumLevel(replayCurrent: false).Subscribe(liveOnly.Add))
            {
                filter.MinimumLevel = LogLevel.Error;
            }

            filter.MinimumLevel = LogLevel.Debug;

            Assert.That(replayed, Is.EqualTo(_expectedReplayedLevels));
            Assert.That(liveOnly, Is.EqualTo(_expectedLiveLevels));
        }

        [Test]
        public void ObserveMinimumLevel_AllowsReentrancyInOnNext_AndHandlesConcurrentMutations()
        {
            var filter = new LogLevelFilter(LogLevel.Warning);
            var observed = new List<LogLevel>();

            using (
                filter
                    .ObserveMinimumLevel(replayCurrent: true)
                    .Subscribe(level =>
                    {
                        observed.Add(level);
                        if (level == LogLevel.Warning)
                        {
                            filter.MinimumLevel = LogLevel.Error;
                        }
                    })
            )
            {
                Assert.That(observed, Is.EqualTo(_expectedReplayedLevels));
            }

            var mutator = Task.Run(() =>
            {
                for (var i = 0; i < 200; i++)
                {
                    filter.MinimumLevel = i % 2 == 0 ? LogLevel.Information : LogLevel.Warning;
                }
            });

            var subscriber = Task.Run(() =>
            {
                for (var i = 0; i < 100; i++)
                {
                    using var sub = filter.ObserveMinimumLevel(replayCurrent: true).Subscribe(_ => { });
                }
            });

            Assert.DoesNotThrow(() => Task.WaitAll(mutator, subscriber));
        }

        [Test]
        public void ObserveMinimumLevel_TakeOne_CompletesSynchronouslyAndDetaches()
        {
            var filter = new LogLevelFilter(LogLevel.Information);
            var observed = new List<LogLevel>();

            var weakTarget = SubscribeTakeOneAndDrop(filter, observed);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.That(observed, Is.EqualTo(new[] { LogLevel.Information }));
            Assert.That(weakTarget.IsAlive, Is.False);

            filter.MinimumLevel = LogLevel.Error;
            Assert.That(observed, Is.EqualTo(new[] { LogLevel.Information }));
        }

        [Test]
        public void ObserveMinimumLevel_WhenOnNextThrows_RecoversDrainingAndDeliversSubsequentChanges()
        {
            var filter = new LogLevelFilter(LogLevel.Information);
            var observed = new List<LogLevel>();
            var throwOnce = true;
            var previousHandler = ObservableSystem.GetUnhandledExceptionHandler();
            ObservableSystem.RegisterUnhandledExceptionHandler(static ex => throw ex);

            try
            {
                using var sub = filter
                    .ObserveMinimumLevel(replayCurrent: false)
                    .Subscribe(
                        new ThrowingObserver<LogLevel>(level =>
                        {
                            observed.Add(level);
                            if (throwOnce && level == LogLevel.Warning)
                            {
                                throwOnce = false;
                                throw new InvalidOperationException("on-next-boom");
                            }
                        })
                    );

                Assert.Throws<InvalidOperationException>(() => filter.MinimumLevel = LogLevel.Warning);
                Assert.DoesNotThrow(() => filter.MinimumLevel = LogLevel.Error);
                Assert.That(observed, Is.EqualTo(new[] { LogLevel.Warning, LogLevel.Error }));
            }
            finally
            {
                ObservableSystem.RegisterUnhandledExceptionHandler(previousHandler);
            }
        }

        [Test]
        public void ObserveAddedClearedAndChanged_TakeOne_CompletesSynchronouslyAndDetaches()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            var addedMessages = new List<string>();
            var clearedCount = 0;
            var changedCount = 0;

            var addedWeak = SubscribeTakeOneAddedAndDrop(buffer, addedMessages);
            var clearedWeak = SubscribeTakeOneClearedAndDrop(buffer, () => clearedCount++);
            var changedWeak = SubscribeTakeOneChangedAndDrop(filter, () => changedCount++);

            buffer.Add(Entry("first"));
            buffer.Clear();
            filter.MinimumLevel = LogLevel.Information;

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.That(addedWeak.IsAlive, Is.False);
            Assert.That(clearedWeak.IsAlive, Is.False);
            Assert.That(changedWeak.IsAlive, Is.False);

            buffer.Add(Entry("second"));
            buffer.Clear();
            filter.MinimumLevel = LogLevel.Warning;

            Assert.That(addedMessages, Is.EqualTo(_expectedSingleMessage));
            Assert.That(clearedCount, Is.EqualTo(1));
            Assert.That(changedCount, Is.EqualTo(1));
        }

        [Test]
        public void ObserveEvents_DisposeDuringOnNextAndConcurrently_DoNotDeadlock()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);

            var addedCount = 0;
            IDisposable? addedSub = null;
            addedSub = buffer
                .ObserveAdded()
                .Subscribe(_ =>
                {
                    addedCount++;
                    addedSub?.Dispose();
                });
            buffer.Add(Entry("one"));
            buffer.Add(Entry("two"));
            Assert.That(addedCount, Is.EqualTo(1));

            var clearedCount = 0;
            IDisposable? clearedSub = null;
            clearedSub = buffer
                .ObserveCleared()
                .Subscribe(_ =>
                {
                    clearedCount++;
                    clearedSub?.Dispose();
                });
            buffer.Clear();
            buffer.Clear();
            Assert.That(clearedCount, Is.EqualTo(1));

            var changedCount = 0;
            IDisposable? changedSub = null;
            changedSub = filter
                .ObserveChanged()
                .Subscribe(_ =>
                {
                    changedCount++;
                    changedSub?.Dispose();
                });
            filter.MinimumLevel = LogLevel.Debug;
            filter.MinimumLevel = LogLevel.Information;
            Assert.That(changedCount, Is.EqualTo(1));

            // OnNext 実行中に別スレッドから Dispose してもデッドロックしないことを検証
            using var entered = new ManualResetEventSlim(false);
            using var allowExit = new ManualResetEventSlim(false);
            IDisposable? concurrentSub = null;
            concurrentSub = buffer
                .ObserveAdded()
                .Subscribe(_ =>
                {
                    entered.Set();
                    allowExit.Wait(TimeSpan.FromSeconds(5));
                });

            var producerTask = Task.Run(() => buffer.Add(Entry("concurrent")));
            Assert.That(entered.Wait(TimeSpan.FromSeconds(5)), Is.True);

            var disposeTask = Task.Run(() => concurrentSub!.Dispose());
            var disposedWhileInOnNext = disposeTask.Wait(TimeSpan.FromSeconds(5));
            allowExit.Set();
            var producerCompleted = producerTask.Wait(TimeSpan.FromSeconds(5));

            Assert.That(disposedWhileInOnNext, Is.True);
            Assert.That(producerCompleted, Is.True);
        }

        [Test]
        public void ObserveChanged_ReceivesGlobalAndCategoryChanges()
        {
            var filter = new LogLevelFilter(LogLevel.Trace);
            var count = 0;

            using (filter.ObserveChanged().Subscribe(_ => count++))
            {
                filter.MinimumLevel = LogLevel.Information;
                filter.SetCategoryLevel("Example.Audio", LogLevel.Error);
                filter.RemoveCategoryLevel("Example.Audio");
            }

            filter.MinimumLevel = LogLevel.Warning;

            Assert.That(count, Is.EqualTo(3));
        }

        [Test]
        public void MultipleSubscribers_DisposeIndependently()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            var bufferCount1 = 0;
            var bufferCount2 = 0;
            var filterCount1 = 0;
            var filterCount2 = 0;

            var bSub1 = buffer.ObserveAdded().Subscribe(_ => bufferCount1++);
            var bSub2 = buffer.ObserveAdded().Subscribe(_ => bufferCount2++);
            var fSub1 = filter.ObserveChanged().Subscribe(_ => filterCount1++);
            var fSub2 = filter.ObserveChanged().Subscribe(_ => filterCount2++);

            buffer.Add(Entry("one"));
            filter.MinimumLevel = LogLevel.Debug;

            bSub1.Dispose();
            fSub1.Dispose();

            buffer.Add(Entry("two"));
            filter.MinimumLevel = LogLevel.Warning;

            bSub2.Dispose();
            fSub2.Dispose();

            Assert.That(bufferCount1, Is.EqualTo(1));
            Assert.That(bufferCount2, Is.EqualTo(2));
            Assert.That(filterCount1, Is.EqualTo(1));
            Assert.That(filterCount2, Is.EqualTo(2));
        }

        [Test]
        public void DisposedSubscriptions_DoNotLeakCapturedTargets()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Information);

            var addedRef = SubscribeAndDisposeAdded(buffer);
            var clearedRef = SubscribeAndDisposeCleared(buffer);
            var minLevelRef = SubscribeAndDisposeMinimumLevel(filter);
            var changedRef = SubscribeAndDisposeChanged(filter);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.That(addedRef.IsAlive, Is.False);
            Assert.That(clearedRef.IsAlive, Is.False);
            Assert.That(minLevelRef.IsAlive, Is.False);
            Assert.That(changedRef.IsAlive, Is.False);
        }

        [Test]
        public void ExtensionMethods_NullArguments_ThrowArgumentNullException()
        {
            LogBuffer? nullBuffer = null;
            LogLevelFilter? nullFilter = null;

            Assert.Throws<ArgumentNullException>(() => nullBuffer!.ObserveAdded());
            Assert.Throws<ArgumentNullException>(() => nullBuffer!.ObserveCleared());
            Assert.Throws<ArgumentNullException>(() => nullFilter!.ObserveMinimumLevel());
            Assert.Throws<ArgumentNullException>(() => nullFilter!.ObserveChanged());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference SubscribeTakeOneAndDrop(LogLevelFilter filter, List<LogLevel> observed)
        {
            var sentinel = new object();
            filter
                .ObserveMinimumLevel(replayCurrent: true)
                .Take(1)
                .Subscribe(level =>
                {
                    GC.KeepAlive(sentinel);
                    observed.Add(level);
                });
            return new WeakReference(sentinel);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference SubscribeTakeOneAddedAndDrop(LogBuffer buffer, List<string> messages)
        {
            var sentinel = new object();
            buffer
                .ObserveAdded()
                .Take(1)
                .Subscribe(entry =>
                {
                    GC.KeepAlive(sentinel);
                    messages.Add(entry.Message);
                });
            return new WeakReference(sentinel);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference SubscribeTakeOneClearedAndDrop(LogBuffer buffer, Action onCleared)
        {
            var sentinel = new object();
            buffer
                .ObserveCleared()
                .Take(1)
                .Subscribe(_ =>
                {
                    GC.KeepAlive(sentinel);
                    onCleared();
                });
            return new WeakReference(sentinel);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference SubscribeTakeOneChangedAndDrop(LogLevelFilter filter, Action onChanged)
        {
            var sentinel = new object();
            filter
                .ObserveChanged()
                .Take(1)
                .Subscribe(_ =>
                {
                    GC.KeepAlive(sentinel);
                    onChanged();
                });
            return new WeakReference(sentinel);
        }

        private sealed class ThrowingObserver<T> : Observer<T>
        {
            private readonly Action<T> _onNext;

            public ThrowingObserver(Action<T> onNext) => _onNext = onNext;

            protected override void OnNextCore(T value) => _onNext(value);

            protected override void OnErrorResumeCore(Exception error) => throw error;

            protected override void OnCompletedCore(Result result) { }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference SubscribeAndDisposeAdded(LogBuffer buffer)
        {
            var sentinel = new object();
            var sub = buffer.ObserveAdded().Subscribe(_ => GC.KeepAlive(sentinel));
            sub.Dispose();
            return new WeakReference(sentinel);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference SubscribeAndDisposeCleared(LogBuffer buffer)
        {
            var sentinel = new object();
            var sub = buffer.ObserveCleared().Subscribe(_ => GC.KeepAlive(sentinel));
            sub.Dispose();
            return new WeakReference(sentinel);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference SubscribeAndDisposeMinimumLevel(LogLevelFilter filter)
        {
            var sentinel = new object();
            var sub = filter.ObserveMinimumLevel(replayCurrent: true).Subscribe(_ => GC.KeepAlive(sentinel));
            sub.Dispose();
            return new WeakReference(sentinel);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference SubscribeAndDisposeChanged(LogLevelFilter filter)
        {
            var sentinel = new object();
            var sub = filter.ObserveChanged().Subscribe(_ => GC.KeepAlive(sentinel));
            sub.Dispose();
            return new WeakReference(sentinel);
        }
    }
}
