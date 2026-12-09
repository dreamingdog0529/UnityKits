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

        [Test]
        public void GetStats_ReturnsFailedZeroedStatsWithDisabledLastResult()
        {
            var stats = FirebaseCore.Disabled.GetStats();

            Assert.That(stats.State, Is.EqualTo(FirebaseInitState.Failed));
            Assert.That(stats.TotalRuns, Is.EqualTo(0));
            Assert.That(stats.TotalDependencyCheckAttempts, Is.EqualTo(0));
            Assert.That(stats.DedupHits, Is.EqualTo(0));
            Assert.That(stats.CacheHits, Is.EqualTo(0));
            Assert.That(stats.TotalFailures, Is.EqualTo(0));
            Assert.That(stats.LastResult.HasValue, Is.True);
            Assert.That(stats.LastResult!.Value.IsSuccess, Is.False);
            Assert.That(stats.LastResult.Value.FailureReason, Is.EqualTo(FirebaseInitFailureReason.Disabled));
        }

        [Test]
        public void WaitUntilReadyAsync_WhenCanceled_ReturnsCanceledTask()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.ThrowsAsync<TaskCanceledException>(async () =>
                await FirebaseCore.Disabled.WaitUntilReadyAsync(cts.Token)
            );
        }
    }
}
