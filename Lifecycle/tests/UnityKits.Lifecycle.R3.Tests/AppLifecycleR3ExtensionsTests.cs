using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;

namespace UnityKits.Lifecycle.R3.Tests
{
    [TestFixture]
    public sealed class AppLifecycleR3ExtensionsTests
    {
        private static readonly bool[] _expectedPauseReplay = [false, true, false];
        private static readonly bool[] _expectedPauseChangesOnly = [true];
        private static readonly bool[] _expectedFocusReplay = [true, false];

        [Test]
        public void R3Assembly_ExposesOnlyAppLifecycleR3Extensions()
        {
            var exportedTypes = typeof(AppLifecycleR3Extensions).Assembly.GetExportedTypes();

            Assert.That(exportedTypes, Is.EquivalentTo(new[] { typeof(AppLifecycleR3Extensions) }));
        }

        [Test]
        public void ObserveIsPaused_ReplaysCurrentByDefault_AndNotifiesChanges()
        {
            using var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            using var subscription = lifecycle.ObserveIsPaused().Subscribe(received.Add);

            lifecycle.SetPaused(true);
            lifecycle.SetPaused(false);

            Assert.That(received, Is.EqualTo(_expectedPauseReplay));
        }

        [Test]
        public void ObserveIsPaused_ReplayCurrentFalse_SkipsInitialValue()
        {
            using var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            using var subscription = lifecycle.ObserveIsPaused(replayCurrent: false).Subscribe(received.Add);

            Assert.That(received, Is.Empty);

            lifecycle.SetPaused(true);
            Assert.That(received, Is.EqualTo(_expectedPauseChangesOnly));
        }

        [Test]
        public void ObserveIsFocused_ReplaysCurrentByDefault_AndNotifiesChanges()
        {
            using var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            using var subscription = lifecycle.ObserveIsFocused().Subscribe(received.Add);

            lifecycle.SetFocused(false);

            Assert.That(received, Is.EqualTo(_expectedFocusReplay));
        }

        [Test]
        public void ObserveLowMemory_NotifiesEachLowMemoryEvent()
        {
            using var lifecycle = new AppLifecycle();
            var count = 0;
            using var subscription = lifecycle.ObserveLowMemory().Subscribe(_ => count++);

            Assert.That(count, Is.EqualTo(0));

            lifecycle.NotifyLowMemory();
            lifecycle.NotifyLowMemory();
            Assert.That(count, Is.EqualTo(2));

            subscription.Dispose();
            lifecycle.NotifyLowMemory();
            Assert.That(count, Is.EqualTo(2));
        }

        [Test]
        public void ObserveQuitting_NotifiesOnceAndCompletes()
        {
            using var lifecycle = new AppLifecycle();
            var observer = new RecordingObserver<Unit>();
            using var subscription = lifecycle.ObserveQuitting().Subscribe(observer);

            Assert.That(observer.Values, Is.Empty);
            Assert.That(observer.IsCompleted, Is.False);

            lifecycle.NotifyQuitting();

            Assert.That(observer.Values, Is.EqualTo(new[] { Unit.Default }));
            Assert.That(observer.IsCompleted, Is.True);
        }

        [Test]
        public void ObserveQuitting_AlreadyQuitting_ReplaysAndCompletesImmediately()
        {
            using var lifecycle = new AppLifecycle();
            lifecycle.NotifyQuitting();

            var observer = new RecordingObserver<Unit>();
            using var subscription = lifecycle.ObserveQuitting().Subscribe(observer);

            Assert.That(observer.Values, Is.EqualTo(new[] { Unit.Default }));
            Assert.That(observer.IsCompleted, Is.True);
        }

        [Test]
        public void ObserveQuitting_AlreadyQuitting_ReplayCurrentFalse_CompletesWithoutValue()
        {
            using var lifecycle = new AppLifecycle();
            lifecycle.NotifyQuitting();

            var observer = new RecordingObserver<Unit>();
            using var subscription = lifecycle.ObserveQuitting(replayCurrent: false).Subscribe(observer);

            Assert.That(observer.Values, Is.Empty);
            Assert.That(observer.IsCompleted, Is.True);
        }

        [Test]
        public void Dispose_StopsNotifications()
        {
            using var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            var subscription = lifecycle.ObserveIsPaused(replayCurrent: false).Subscribe(received.Add);

            subscription.Dispose();
            lifecycle.SetPaused(true);

            Assert.That(received, Is.Empty);
        }

        [Test]
        public void Dispose_IsIdempotent()
        {
            using var lifecycle = new AppLifecycle();
            var subscription = lifecycle.ObserveIsPaused().Subscribe(static _ => { });

            subscription.Dispose();

            Assert.That(() => subscription.Dispose(), Throws.Nothing);
        }

        [Test]
        public void NullLifecycle_ThrowsArgumentNullException()
        {
            IAppLifecycle lifecycle = null!;

            Assert.That(() => lifecycle.ObserveIsPaused(), Throws.ArgumentNullException);
            Assert.That(() => lifecycle.ObserveIsFocused(), Throws.ArgumentNullException);
            Assert.That(() => lifecycle.ObserveLowMemory(), Throws.ArgumentNullException);
            Assert.That(() => lifecycle.ObserveQuitting(), Throws.ArgumentNullException);
        }

        private sealed class RecordingObserver<T> : Observer<T>
        {
            public List<T> Values { get; } = new();

            public bool IsCompleted { get; private set; }

            protected override void OnNextCore(T value)
            {
                Values.Add(value);
            }

            protected override void OnErrorResumeCore(Exception error)
            {
                throw error;
            }

            protected override void OnCompletedCore(Result result)
            {
                IsCompleted = true;
            }
        }
    }
}
