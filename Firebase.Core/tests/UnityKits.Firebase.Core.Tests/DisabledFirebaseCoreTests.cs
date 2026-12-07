using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Firebase.Core.Tests
{
    public sealed class DisabledFirebaseCoreTests
    {
        [Test]
        public void Instance_IsSingleton()
        {
            Assert.That(FirebaseCore.Disabled, Is.SameAs(DisabledFirebaseCore.Instance));
            Assert.That(DisabledFirebaseCore.Instance, Is.SameAs(DisabledFirebaseCore.Instance));
        }

        [Test]
        public async Task EnsureInitializedAsync_ReturnsDisabledResultSynchronously()
        {
            var core = FirebaseCore.Disabled;
            var task = core.EnsureInitializedAsync();

            Assert.That(task.IsCompletedSuccessfully, Is.True);
            var result = await task;
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.Disabled));
            Assert.That(core.IsReady, Is.False);
            Assert.That(core.State, Is.EqualTo(FirebaseInitState.Failed));
        }

        [Test]
        public async Task WaitUntilReadyAsync_ReturnsFalseSynchronously()
        {
            var core = FirebaseCore.Disabled;
            var task = core.WaitUntilReadyAsync();

            Assert.That(task.IsCompletedSuccessfully, Is.True);
            Assert.That(await task, Is.False);
        }

        [Test]
        public void EnsureInitializedAsync_WhenCanceled_ReturnsCanceledTask()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.ThrowsAsync<TaskCanceledException>(async () =>
                await FirebaseCore.Disabled.EnsureInitializedAsync(cts.Token)
            );
        }

        [Test]
        public void OnReady_DoesNotInvokeAndValidatesNull()
        {
            var called = false;
            using var subscription = FirebaseCore.Disabled.OnReady(() => called = true);
            Assert.That(called, Is.False);
            Assert.Throws<ArgumentNullException>(() => FirebaseCore.Disabled.OnReady(null!));
        }

        [Test]
        public void StartBackgroundInitialization_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => FirebaseCore.Disabled.StartBackgroundInitialization());
        }
    }
}
