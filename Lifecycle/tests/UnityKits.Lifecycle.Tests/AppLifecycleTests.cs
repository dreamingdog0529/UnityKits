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
        private static readonly bool[] _expectedReentrancyPause = [true, false];
        private static readonly bool[] _expectedReentrancyFocus = [false, true];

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

            lifecycle.SetPaused(true);
            lifecycle.SetPaused(false);
            lifecycle.SetPaused(true);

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

            lifecycle.SetPaused(true);

            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void SetFocused_UpdatesStateAndNotifiesEachChange()
        {
            using var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            lifecycle.IsFocusedChanged += received.Add;

            lifecycle.SetFocused(false);
            lifecycle.SetFocused(true);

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

            lifecycle.SetFocused(true);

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

            lifecycle.NotifyLowMemory();
            lifecycle.NotifyLowMemory();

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

            lifecycle.NotifyQuitting();
            lifecycle.NotifyQuitting();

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
        public async Task WaitForQuitAsync_WhenCanceledWhileWaiting_ThrowsOperationCanceledException()
        {
            using var lifecycle = new AppLifecycle();
            using var cts = new CancellationTokenSource();

            var waitTask = lifecycle.WaitForQuitAsync(cts.Token);
            Assert.That(waitTask.IsCompleted, Is.False);

            await Task.Run(cts.Cancel);

            _ = Assert.CatchAsync<OperationCanceledException>(async () =>
                await waitTask.WaitAsync(TimeSpan.FromSeconds(5))
            );
        }

        [Test]
        public async Task WaitForQuitAsync_WithCancelableToken_CompletesWhenNotifyQuittingIsCalled()
        {
            using var lifecycle = new AppLifecycle();
            using var cts = new CancellationTokenSource();

            var waitTask = lifecycle.WaitForQuitAsync(cts.Token);
            Assert.That(waitTask.IsCompleted, Is.False);

            lifecycle.NotifyQuitting();

            await waitTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(waitTask.IsCompletedSuccessfully, Is.True);
            Assert.That(() => cts.Cancel(), Throws.Nothing);
        }

        [Test]
        public void WaitForQuitAsync_WhenAlreadyQuittingAndPreCanceled_ReturnsCompletedTask()
        {
            using var lifecycle = new AppLifecycle();
            lifecycle.NotifyQuitting();

            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var task = lifecycle.WaitForQuitAsync(cts.Token);

            Assert.That(task.IsCompletedSuccessfully, Is.True);
        }

        [Test]
        public async Task WaitForQuitAsync_CancelingOneWaiter_DoesNotAffectOtherWaiters()
        {
            using var lifecycle = new AppLifecycle();
            using var cts1 = new CancellationTokenSource();
            using var cts2 = new CancellationTokenSource();

            var wait1 = lifecycle.WaitForQuitAsync(cts1.Token);
            var wait2 = lifecycle.WaitForQuitAsync(cts2.Token);

            cts1.Cancel();
            _ = Assert.CatchAsync<OperationCanceledException>(async () =>
                await wait1.WaitAsync(TimeSpan.FromSeconds(5))
            );

            Assert.That(wait2.IsCompleted, Is.False);

            lifecycle.NotifyQuitting();

            await wait2.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(wait2.IsCompletedSuccessfully, Is.True);
        }

        [Test]
        public async Task WaitForQuitAsync_CompletesWhenNotifyQuittingIsCalledFromBackgroundThread()
        {
            using var lifecycle = new AppLifecycle();
            var waitTask = lifecycle.WaitForQuitAsync();

            var triggerTask = Task.Run(lifecycle.NotifyQuitting);

            await Task.WhenAll(waitTask, triggerTask).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(waitTask.IsCompletedSuccessfully, Is.True);
        }

        [Test]
        public async Task NotifyQuitting_WhenQuittingTokenCallbackThrows_CompletesWaiterAndInvokesQuittingAndRethrows()
        {
            using var lifecycle = new AppLifecycle();
            var expectedException = new InvalidOperationException("token callback failed");
            var waitTask = lifecycle.WaitForQuitAsync();
            var quittingCount = 0;

            using var registration = lifecycle.QuittingToken.Register(() => throw expectedException);
            lifecycle.Quitting += () => quittingCount++;

            var thrown = Assert.Throws<AggregateException>(lifecycle.NotifyQuitting);

            Assert.That(thrown, Is.Not.Null);
            Assert.That(thrown!.Flatten().InnerExceptions, Has.Member(expectedException));
            Assert.That(quittingCount, Is.EqualTo(1));
            await waitTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(waitTask.IsCompletedSuccessfully, Is.True);
        }

        [Test]
        public async Task NotifyQuitting_WhenTokenCallbackAndQuittingEventBothThrow_ThrowsAggregateExceptionWithBoth()
        {
            using var lifecycle = new AppLifecycle();
            var tokenException = new InvalidOperationException("token callback failed");
            var eventException = new InvalidOperationException("quitting event failed");
            var waitTask = lifecycle.WaitForQuitAsync();

            using var registration = lifecycle.QuittingToken.Register(() => throw tokenException);
            lifecycle.Quitting += () => throw eventException;

            var thrown = Assert.Throws<AggregateException>(lifecycle.NotifyQuitting);

            Assert.That(thrown, Is.Not.Null);
            var flattened = thrown!.Flatten().InnerExceptions;
            Assert.That(flattened, Has.Member(tokenException));
            Assert.That(flattened, Has.Member(eventException));
            await waitTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(waitTask.IsCompletedSuccessfully, Is.True);
        }

        [Test]
        public async Task Dispose_BeforeQuitting_CancelsPendingWaitForQuitAsync()
        {
            var lifecycle = new AppLifecycle();
            using var cts = new CancellationTokenSource();
            var waitNoToken = lifecycle.WaitForQuitAsync();
            var waitWithToken = lifecycle.WaitForQuitAsync(cts.Token);

            lifecycle.Dispose();

            var canceledNoToken = false;
            try
            {
                await waitNoToken.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (OperationCanceledException)
            {
                canceledNoToken = true;
            }

            var canceledWithToken = false;
            try
            {
                await waitWithToken.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (OperationCanceledException)
            {
                canceledWithToken = true;
            }

            Assert.That(canceledNoToken, Is.True);
            Assert.That(canceledWithToken, Is.True);
        }

        [Test]
        public void WaitForQuitAsync_AfterDisposeWhileNotQuitting_ThrowsObjectDisposedException()
        {
            var lifecycle = new AppLifecycle();
            lifecycle.Dispose();

            Assert.That(() => lifecycle.WaitForQuitAsync(), Throws.TypeOf<ObjectDisposedException>());
        }

        [Test]
        public void AfterNotifyQuittingAndDispose_QuittingTokenIsCanceledAndWaitForQuitAsyncIsCompletedTask()
        {
            var lifecycle = new AppLifecycle();
            lifecycle.NotifyQuitting();
            lifecycle.Dispose();

            Assert.That(lifecycle.QuittingToken.IsCancellationRequested, Is.True);
            Assert.That(lifecycle.WaitForQuitAsync(), Is.SameAs(Task.CompletedTask));
        }

        [Test]
        public void AfterDispose_MutationsAndNotificationsAreNoOp()
        {
            var lifecycle = new AppLifecycle();
            var pauseCount = 0;
            var focusCount = 0;
            var lowMemoryCount = 0;
            var quittingCount = 0;

            lifecycle.IsPausedChanged += _ => pauseCount++;
            lifecycle.IsFocusedChanged += _ => focusCount++;
            lifecycle.LowMemory += () => lowMemoryCount++;
            lifecycle.Quitting += () => quittingCount++;

            lifecycle.Dispose();

            lifecycle.SetPaused(true);
            lifecycle.SetFocused(false);
            lifecycle.NotifyLowMemory();
            lifecycle.NotifyQuitting();

            Assert.That(lifecycle.IsPaused, Is.False);
            Assert.That(lifecycle.IsFocused, Is.True);
            Assert.That(lifecycle.IsQuitting, Is.False);
            Assert.That(pauseCount, Is.EqualTo(0));
            Assert.That(focusCount, Is.EqualTo(0));
            Assert.That(lowMemoryCount, Is.EqualTo(0));
            Assert.That(quittingCount, Is.EqualTo(0));
        }

        [Test]
        public void SetPaused_ReentrancyFromSubscriber_PreservesFinalStateOrderForSubsequentSubscribers()
        {
            using var lifecycle = new AppLifecycle();
            var subscriberA = new List<bool>();
            var subscriberB = new List<bool>();
            var reentered = false;

            lifecycle.IsPausedChanged += value =>
            {
                subscriberA.Add(value);
                if (!reentered && value)
                {
                    reentered = true;
                    lifecycle.SetPaused(false);
                }
            };
            lifecycle.IsPausedChanged += subscriberB.Add;

            lifecycle.SetPaused(true);

            Assert.That(lifecycle.IsPaused, Is.False);
            Assert.That(subscriberA, Is.EqualTo(_expectedReentrancyPause));
            Assert.That(subscriberB, Is.EqualTo(_expectedReentrancyPause));
            Assert.That(subscriberB[^1], Is.EqualTo(lifecycle.IsPaused));
        }

        [Test]
        public void SetFocused_ReentrancyFromSubscriber_PreservesFinalStateOrderForSubsequentSubscribers()
        {
            using var lifecycle = new AppLifecycle();
            var subscriberA = new List<bool>();
            var subscriberB = new List<bool>();
            var reentered = false;

            lifecycle.IsFocusedChanged += value =>
            {
                subscriberA.Add(value);
                if (!reentered && !value)
                {
                    reentered = true;
                    lifecycle.SetFocused(true);
                }
            };
            lifecycle.IsFocusedChanged += subscriberB.Add;

            lifecycle.SetFocused(false);

            Assert.That(lifecycle.IsFocused, Is.True);
            Assert.That(subscriberA, Is.EqualTo(_expectedReentrancyFocus));
            Assert.That(subscriberB, Is.EqualTo(_expectedReentrancyFocus));
            Assert.That(subscriberB[^1], Is.EqualTo(lifecycle.IsFocused));
        }

        [Test]
        public void NotifyQuitting_ReentrancyFromSubscriber_InvokesOnlyOnce()
        {
            using var lifecycle = new AppLifecycle();
            var count = 0;

            lifecycle.Quitting += () =>
            {
                count++;
                lifecycle.NotifyQuitting();
            };

            lifecycle.NotifyQuitting();

            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void QuittingToken_RepeatedAccess_ReturnsSameToken()
        {
            using var lifecycle = new AppLifecycle();

            var first = lifecycle.QuittingToken;
            var second = lifecycle.QuittingToken;

            Assert.That(second, Is.EqualTo(first));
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
