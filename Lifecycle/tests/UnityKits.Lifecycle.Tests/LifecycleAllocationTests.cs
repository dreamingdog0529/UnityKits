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
            lifecycle.Quitting += static () => { };

            for (var i = 0; i < 100; i++)
            {
                lifecycle.SetPaused(i % 2 == 0);
                lifecycle.SetFocused(i % 2 == 0);
                lifecycle.NotifyLowMemory();
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++)
            {
                lifecycle.SetPaused(i % 2 == 0);
                lifecycle.SetFocused(i % 2 == 0);
                lifecycle.NotifyLowMemory();
            }

            lifecycle.NotifyQuitting();
            var completed = lifecycle.WaitForQuitAsync();
            var token = lifecycle.QuittingToken;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(completed.IsCompletedSuccessfully, Is.True);
            Assert.That(token.IsCancellationRequested, Is.True);
            Assert.That(allocated, Is.EqualTo(0));
        }
    }
}
