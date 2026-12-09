using System;
using System.Collections.Generic;
using System.Linq;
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
        private static readonly bool[] _expectedFocusChangesOnly = [false];
        private static readonly bool[] _expectedFocusReentrancy = [true, false, true];
        private static readonly bool[] _expectedSingleFalse = [false];
        private static readonly bool[] _expectedSingleTrue = [true];
        private static readonly Unit[] _expectedQuittingUnit = [Unit.Default];

        [Test]
        public void R3Assembly_ExposesOnlyAppLifecycleR3Extensions()
        {
            var exportedTypes = typeof(AppLifecycleR3Extensions)
                .Assembly.GetExportedTypes()
                .Where(t => t.Namespace == "UnityKits.Lifecycle.R3")
                .ToArray();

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

            Assert.That(observer.Values, Is.EqualTo(_expectedQuittingUnit));
            Assert.That(observer.IsCompleted, Is.True);
            Assert.That(observer.CompletedResult?.IsSuccess, Is.True);
        }

        [Test]
        public void ObserveQuitting_AlreadyQuitting_ReplaysAndCompletesImmediately()
        {
            using var lifecycle = new AppLifecycle();
            lifecycle.NotifyQuitting();

            var observer = new RecordingObserver<Unit>();
            using var subscription = lifecycle.ObserveQuitting().Subscribe(observer);

            Assert.That(observer.Values, Is.EqualTo(_expectedQuittingUnit));
            Assert.That(observer.IsCompleted, Is.True);
            Assert.That(observer.CompletedResult?.IsSuccess, Is.True);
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
            Assert.That(observer.CompletedResult?.IsSuccess, Is.True);
        }

        [Test]
        public void ObserveQuitting_ReplayCurrentFalse_BeforeQuitting_NotifiesAndCompletesOnQuit()
        {
            using var lifecycle = new AppLifecycle();
            var observer = new RecordingObserver<Unit>();
            using var subscription = lifecycle.ObserveQuitting(replayCurrent: false).Subscribe(observer);

            Assert.That(observer.Values, Is.Empty);
            Assert.That(observer.IsCompleted, Is.False);

            lifecycle.NotifyQuitting();

            Assert.That(observer.Values, Is.EqualTo(_expectedQuittingUnit));
            Assert.That(observer.IsCompleted, Is.True);
            Assert.That(observer.CompletedResult?.IsSuccess, Is.True);
        }

        [Test]
        public void ObserveIsFocused_ReplayCurrentFalse_SkipsInitialValue()
        {
            using var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            using var subscription = lifecycle.ObserveIsFocused(replayCurrent: false).Subscribe(received.Add);

            Assert.That(received, Is.Empty);

            lifecycle.SetFocused(false);
            Assert.That(received, Is.EqualTo(_expectedFocusChangesOnly));
        }

        [Test]
        public void ObserveIsPaused_TakeOne_DetachesSynchronouslyOnInitialReplay()
        {
            using var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            using var subscription = lifecycle.ObserveIsPaused().Take(1).Subscribe(received.Add);

            lifecycle.SetPaused(true);
            lifecycle.SetPaused(false);

            Assert.That(received, Is.EqualTo(_expectedSingleFalse));
        }

        [Test]
        public void ObserveIsFocused_TakeOne_DetachesSynchronouslyOnInitialReplay()
        {
            using var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            using var subscription = lifecycle.ObserveIsFocused().Take(1).Subscribe(received.Add);

            lifecycle.SetFocused(false);
            lifecycle.SetFocused(true);

            Assert.That(received, Is.EqualTo(_expectedSingleTrue));
        }

        [Test]
        public void ObserveIsPaused_ReentrancyDuringInitialReplay_DoesNotDropChange()
        {
            using var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            var reentered = false;

            using var subscription = lifecycle
                .ObserveIsPaused()
                .Subscribe(value =>
                {
                    received.Add(value);
                    if (!reentered)
                    {
                        reentered = true;
                        lifecycle.SetPaused(true);
                    }
                });

            lifecycle.SetPaused(false);

            Assert.That(received, Is.EqualTo(_expectedPauseReplay));
        }

        [Test]
        public void ObserveIsFocused_ReentrancyDuringInitialReplay_DoesNotDropChange()
        {
            using var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            var reentered = false;

            using var subscription = lifecycle
                .ObserveIsFocused()
                .Subscribe(value =>
                {
                    received.Add(value);
                    if (!reentered)
                    {
                        reentered = true;
                        lifecycle.SetFocused(false);
                    }
                });

            lifecycle.SetFocused(true);

            Assert.That(received, Is.EqualTo(_expectedFocusReentrancy));
        }

        [Test]
        public void ObserveIsFocused_Dispose_StopsNotificationsAndIsIdempotent()
        {
            using var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            var subscription = lifecycle.ObserveIsFocused(replayCurrent: false).Subscribe(received.Add);

            subscription.Dispose();
            Assert.That(() => subscription.Dispose(), Throws.Nothing);

            lifecycle.SetFocused(false);

            Assert.That(received, Is.Empty);
        }

        [Test]
        public void ObserveQuitting_DisposeBeforeQuitting_StopsNotificationsAndIsIdempotent()
        {
            using var lifecycle = new AppLifecycle();
            var observer = new RecordingObserver<Unit>();
            var subscription = lifecycle.ObserveQuitting().Subscribe(observer);

            subscription.Dispose();
            Assert.That(() => subscription.Dispose(), Throws.Nothing);

            lifecycle.NotifyQuitting();

            Assert.That(observer.Values, Is.Empty);
            Assert.That(observer.IsCompleted, Is.False);
        }

        [Test]
        public void ObserveQuitting_AlreadyQuitting_DisposeIsIdempotent()
        {
            using var lifecycle = new AppLifecycle();
            lifecycle.NotifyQuitting();

            var subscription = lifecycle.ObserveQuitting().Subscribe(static _ => { });

            subscription.Dispose();
            Assert.That(() => subscription.Dispose(), Throws.Nothing);
        }

        [Test]
        public void MultipleSubscribers_DisposingOne_DoesNotAffectOthers()
        {
            using var lifecycle = new AppLifecycle();
            var observable = lifecycle.ObserveIsPaused(replayCurrent: false);
            var firstReceived = new List<bool>();
            var secondReceived = new List<bool>();

            var firstSub = observable.Subscribe(firstReceived.Add);
            using var secondSub = observable.Subscribe(secondReceived.Add);

            lifecycle.SetPaused(true);
            firstSub.Dispose();
            lifecycle.SetPaused(false);

            Assert.That(firstReceived, Is.EqualTo(_expectedPauseChangesOnly));
            Assert.That(secondReceived, Is.EqualTo(_expectedFocusReplay));
        }

        [Test]
        public void SteadyStateNotifications_AllocateZeroBytes()
        {
            using var lifecycle = new AppLifecycle();
            using var pauseSub = lifecycle.ObserveIsPaused(replayCurrent: false).Subscribe(static _ => { });
            using var focusSub = lifecycle.ObserveIsFocused(replayCurrent: false).Subscribe(static _ => { });
            using var lowMemorySub = lifecycle.ObserveLowMemory().Subscribe(static _ => { });

            for (var i = 0; i < 100; i++)
            {
                var value = i % 2 == 0;
                lifecycle.SetPaused(value);
                lifecycle.SetFocused(value);
                lifecycle.NotifyLowMemory();
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++)
            {
                var value = i % 2 == 0;
                lifecycle.SetPaused(value);
                lifecycle.SetFocused(value);
                lifecycle.NotifyLowMemory();
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.EqualTo(0));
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

            public Result? CompletedResult { get; private set; }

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
                CompletedResult = result;
            }
        }
    }
}
