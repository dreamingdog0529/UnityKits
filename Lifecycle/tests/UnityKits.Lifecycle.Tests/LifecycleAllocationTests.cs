using System;
using NUnit.Framework;

namespace UnityKits.Lifecycle.Tests
{
    [TestFixture]
    public sealed class LifecycleAllocationTests
    {
        [Test]
        public void StateUpdatesAndNotifications_InSteadyState_AllocateZeroBytes()
        {
            using var lifecycle = new AppLifecycle();
            lifecycle.IsPausedChanged += static _ => { };
            lifecycle.IsFocusedChanged += static _ => { };
            lifecycle.LowMemory += static () => { };

            for (var i = 0; i < 100; i++)
            {
                var value = i % 2 == 0;
                lifecycle.SetPaused(value);
                lifecycle.SetPaused(value);
                lifecycle.SetFocused(value);
                lifecycle.SetFocused(value);
                lifecycle.NotifyLowMemory();
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++)
            {
                var value = i % 2 == 0;
                lifecycle.SetPaused(value);
                lifecycle.SetPaused(value);
                lifecycle.SetFocused(value);
                lifecycle.SetFocused(value);
                lifecycle.NotifyLowMemory();
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.EqualTo(0));
        }

        [Test]
        public void NotifyQuitting_WithPreAllocatedTokenAndWaiter_AllocatesZeroBytes()
        {
            using (var warmup = new AppLifecycle())
            {
                warmup.Quitting += static () => { };
                _ = warmup.QuittingToken;
                _ = warmup.WaitForQuitAsync();
                warmup.NotifyQuitting();
                _ = warmup.WaitForQuitAsync();
                _ = warmup.QuittingToken;
            }

            using var lifecycle = new AppLifecycle();
            lifecycle.Quitting += static () => { };
            var token = lifecycle.QuittingToken;
            var waitTask = lifecycle.WaitForQuitAsync();

            var before = GC.GetAllocatedBytesForCurrentThread();
            lifecycle.NotifyQuitting();
            var completed = lifecycle.WaitForQuitAsync();
            var postQuitToken = lifecycle.QuittingToken;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(waitTask.IsCompletedSuccessfully, Is.True);
            Assert.That(token.IsCancellationRequested, Is.True);
            Assert.That(completed.IsCompletedSuccessfully, Is.True);
            Assert.That(postQuitToken.IsCancellationRequested, Is.True);
            Assert.That(allocated, Is.EqualTo(0));
        }
    }
}
