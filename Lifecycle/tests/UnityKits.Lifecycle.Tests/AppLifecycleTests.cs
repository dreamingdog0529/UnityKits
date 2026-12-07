using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Lifecycle.Tests
{
    [TestFixture]
    public sealed class AppLifecycleTests
    {
        private static readonly bool[] _expectedPauseCycle = [true, false, true];
        private static readonly bool[] _expectedFocusCycle = [false, true];

        [Test]
        public void Defaults_AreNotPaused_Focused_NotQuitting_Active()
        {
            using var lifecycle = new AppLifecycle();

            Assert.That(lifecycle.IsPaused, Is.False);
            Assert.That(lifecycle.IsFocused, Is.True);
            Assert.That(lifecycle.IsQuitting, Is.False);
            Assert.That(lifecycle.IsActive, Is.True);
        }

        [Test]
        public void Constructor_OverridesInitialState()
        {
            using var lifecycle = new AppLifecycle(initialPaused: true, initialFocused: false);

            Assert.That(lifecycle.IsPaused, Is.True);
            Assert.That(lifecycle.IsFocused, Is.False);
            Assert.That(lifecycle.IsQuitting, Is.False);
            Assert.That(lifecycle.IsActive, Is.False);
        }

        [Test]
        public void SetPaused_UpdatesStateAndNotifiesEachChange()
        {
            using var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            lifecycle.IsPausedChanged += received.Add;

            var returned = lifecycle.SetPaused(true).SetPaused(false).SetPaused(true);

            Assert.That(returned, Is.SameAs(lifecycle));
            Assert.That(lifecycle.IsPaused, Is.True);
            Assert.That(lifecycle.IsActive, Is.False);
            Assert.That(received, Is.EqualTo(_expectedPauseCycle));
        }

        [Test]
        public void SetPaused_SameValue_DoesNotNotify()
        {
            using var lifecycle = new AppLifecycle(initialPaused: true);
            var count = 0;
            lifecycle.IsPausedChanged += _ => count++;

            var returned = lifecycle.SetPaused(true);

            Assert.That(returned, Is.SameAs(lifecycle));
            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void SetFocused_UpdatesStateAndNotifiesEachChange()
        {
            using var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            lifecycle.IsFocusedChanged += received.Add;

            var returned = lifecycle.SetFocused(false).SetFocused(true);

            Assert.That(returned, Is.SameAs(lifecycle));
            Assert.That(lifecycle.IsFocused, Is.True);
            Assert.That(lifecycle.IsActive, Is.True);
            Assert.That(received, Is.EqualTo(_expectedFocusCycle));
        }

        [Test]
        public void SetFocused_SameValue_DoesNotNotify()
        {
            using var lifecycle = new AppLifecycle();
            var count = 0;
            lifecycle.IsFocusedChanged += _ => count++;

            var returned = lifecycle.SetFocused(true);

            Assert.That(returned, Is.SameAs(lifecycle));
            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void IsActive_ReflectsCombinedState()
        {
            using var lifecycle = new AppLifecycle();
            Assert.That(lifecycle.IsActive, Is.True);

            lifecycle.SetPaused(true);
            Assert.That(lifecycle.IsActive, Is.False);

            lifecycle.SetPaused(false);
            Assert.That(lifecycle.IsActive, Is.True);

            lifecycle.SetFocused(false);
            Assert.That(lifecycle.IsActive, Is.False);

            lifecycle.SetFocused(true);
            Assert.That(lifecycle.IsActive, Is.True);

            lifecycle.NotifyQuitting();
            Assert.That(lifecycle.IsActive, Is.False);
        }

        [Test]
        public void NotifyLowMemory_NotifiesEveryCallUntilQuitting()
        {
            using var lifecycle = new AppLifecycle();
            var count = 0;
            lifecycle.LowMemory += () => count++;

            var returned = lifecycle.NotifyLowMemory().NotifyLowMemory();

            Assert.That(returned, Is.SameAs(lifecycle));
            Assert.That(count, Is.EqualTo(2));

            lifecycle.NotifyQuitting();
            lifecycle.NotifyLowMemory();

            Assert.That(count, Is.EqualTo(2));
        }

        [Test]
        public void NotifyQuitting_SetsIsQuittingAndNotifiesOnlyOnce()
        {
            using var lifecycle = new AppLifecycle();
            var count = 0;
            lifecycle.Quitting += () => count++;

            var returned = lifecycle.NotifyQuitting().NotifyQuitting();

            Assert.That(returned, Is.SameAs(lifecycle));
            Assert.That(lifecycle.IsQuitting, Is.True);
            Assert.That(lifecycle.IsActive, Is.False);
            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void QuittingToken_CancelsWhenQuitting()
        {
            using var lifecycle = new AppLifecycle();
            var token = lifecycle.QuittingToken;

            Assert.That(token.IsCancellationRequested, Is.False);

            lifecycle.NotifyQuitting();

            Assert.That(token.IsCancellationRequested, Is.True);
        }

        [Test]
        public void QuittingToken_WhenAlreadyQuitting_ReturnsCanceledToken()
        {
            using var lifecycle = new AppLifecycle();
            lifecycle.NotifyQuitting();

            Assert.That(lifecycle.QuittingToken.IsCancellationRequested, Is.True);
        }

        [Test]
        public void QuittingToken_AfterDisposeWhileNotQuitting_ThrowsObjectDisposedException()
        {
            var lifecycle = new AppLifecycle();
            lifecycle.Dispose();

            Assert.That(() => lifecycle.QuittingToken, Throws.TypeOf<ObjectDisposedException>());
        }

        [Test]
        public async Task WaitForQuitAsync_CompletesWhenNotifyQuittingIsCalled()
        {
            using var lifecycle = new AppLifecycle();
            var wait1 = lifecycle.WaitForQuitAsync();
            var wait2 = lifecycle.WaitForQuitAsync();

            Assert.That(wait1.IsCompleted, Is.False);
            Assert.That(wait2.IsCompleted, Is.False);

            lifecycle.NotifyQuitting();

            await Task.WhenAll(wait1, wait2);
            Assert.That(wait1.IsCompletedSuccessfully, Is.True);
            Assert.That(wait2.IsCompletedSuccessfully, Is.True);
        }

        [Test]
        public void WaitForQuitAsync_WhenAlreadyQuitting_ReturnsCompletedTask()
        {
            using var lifecycle = new AppLifecycle();
            lifecycle.NotifyQuitting();

            var task = lifecycle.WaitForQuitAsync();

            Assert.That(task.IsCompletedSuccessfully, Is.True);
        }

        [Test]
        public void WaitForQuitAsync_WhenPreCanceled_ReturnsCanceledTask()
        {
            using var lifecycle = new AppLifecycle();
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var task = lifecycle.WaitForQuitAsync(cts.Token);

            Assert.That(task.IsCanceled, Is.True);
        }

        [Test]
        public void WaitForQuitAsync_WhenCanceledWhileWaiting_ThrowsOperationCanceledException()
        {
            using var lifecycle = new AppLifecycle();
            using var cts = new CancellationTokenSource();

            var waitTask = lifecycle.WaitForQuitAsync(cts.Token);
            Assert.That(waitTask.IsCompleted, Is.False);

            cts.Cancel();

            Assert.That(async () => await waitTask, Throws.InstanceOf<OperationCanceledException>());
        }

        [Test]
        public void UnsubscribedHandler_IsNotNotified()
        {
            using var lifecycle = new AppLifecycle();
            var count = 0;
            Action<bool> handler = _ => count++;
            lifecycle.IsPausedChanged += handler;
            lifecycle.IsPausedChanged -= handler;

            lifecycle.SetPaused(true);

            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void Dispose_IsIdempotent()
        {
            var lifecycle = new AppLifecycle();
            _ = lifecycle.QuittingToken;

            lifecycle.Dispose();

            Assert.That(() => lifecycle.Dispose(), Throws.Nothing);
        }
    }
}
