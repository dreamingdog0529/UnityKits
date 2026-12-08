using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using R3;

namespace UnityKits.Logging.R3.Tests
{
    public sealed class LoggingR3ExtensionsTests
    {
        private static readonly string[] _expectedMessages = { "first", "second" };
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
            filter.MinimumLevel = LogLevel.Error;

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.That(observed, Is.EqualTo(new[] { LogLevel.Information }));
            Assert.That(weakTarget.IsAlive, Is.False);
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
