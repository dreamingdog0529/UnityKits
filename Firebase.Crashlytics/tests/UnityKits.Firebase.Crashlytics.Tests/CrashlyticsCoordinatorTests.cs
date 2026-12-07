using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class CrashlyticsCoordinatorTests
    {
        private static readonly CrashlyticsInitializationState[] _expectedSuccessStates =
        {
            CrashlyticsInitializationState.Initializing,
            CrashlyticsInitializationState.Succeeded,
        };
        private static readonly string[] _expectedBootCalls = { "Log:boot-1", "SetUserId:u-42" };
        private static readonly string[] _expectedRecoveryCalls = { "Log:after-recovery" };
        private static readonly bool[] _expectedTwoTrues = { true, true };
        private static readonly string[] _expectedEarlyLogs = { "early" };

        [Test]
        public async Task InitializeAsync_Success_FlushesBufferedCallsAndCachesResult()
        {
            var fake = new FakeCrashReporter();
            var backend = new ScriptedBackend(_ => new ValueTask<ICrashReporter?>(fake));
            var coordinator = CrashlyticsBuilder
                .Create(backend)
                .WithBufferCapacity(16)
                .WithCollectionEnabled(true)
                .Build();
            var states = new List<CrashlyticsInitializationState>();
            coordinator.StateChanged += states.Add;

            coordinator.Reporter.Log("boot-1");
            coordinator.Reporter.SetUserId("u-42");

            var first = await coordinator.InitializeAsync();
            var second = await coordinator.InitializeAsync();

            Assert.That(first, Is.True);
            Assert.That(second, Is.True);
            Assert.That(coordinator.IsInitialized, Is.True);
            Assert.That(coordinator.State, Is.EqualTo(CrashlyticsInitializationState.Succeeded));
            Assert.That(coordinator.AttemptCount, Is.EqualTo(1));
            Assert.That(backend.CallCount, Is.EqualTo(1));
            Assert.That(states, Is.EqualTo(_expectedSuccessStates));
            Assert.That(fake.CallOrder, Is.EqualTo(_expectedBootCalls));
        }

        [Test]
        public async Task InitializeAsync_Failure_DiscardsBufferToNoOpAndAllowsRetry()
        {
            var fake = new FakeCrashReporter();
            var attempt = 0;
            var backend = new ScriptedBackend(_ =>
            {
                attempt++;
                return new ValueTask<ICrashReporter?>(attempt == 1 ? null : fake);
            });
            var coordinator = new CrashlyticsCoordinator(backend);

            coordinator.Reporter.Log("discard-me");
            var first = await coordinator.InitializeAsync();

            Assert.That(first, Is.False);
            Assert.That(coordinator.IsInitialized, Is.False);
            Assert.That(coordinator.State, Is.EqualTo(CrashlyticsInitializationState.Failed));
            Assert.That(coordinator.BufferedReporter.BufferedCount, Is.EqualTo(0));
            Assert.That(coordinator.AttemptCount, Is.EqualTo(1));

            // Calls while failed are No-Op
            coordinator.Reporter.Log("noop-while-failed");

            // Retry succeeds
            var second = await coordinator.InitializeAsync();

            Assert.That(second, Is.True);
            Assert.That(coordinator.IsInitialized, Is.True);
            Assert.That(coordinator.State, Is.EqualTo(CrashlyticsInitializationState.Succeeded));
            Assert.That(coordinator.AttemptCount, Is.EqualTo(2));
            Assert.That(fake.CallOrder, Is.Empty);

            coordinator.Reporter.Log("after-recovery");
            Assert.That(fake.CallOrder, Is.EqualTo(_expectedRecoveryCalls));
        }

        [Test]
        public async Task InitializeAsync_BackendThrows_TreatedAsFailureAndRetryable()
        {
            var backend = new ScriptedBackend(_ => throw new InvalidOperationException("network error"));
            var coordinator = new CrashlyticsCoordinator(backend);
            coordinator.Reporter.Log("buffered");

            var succeeded = await coordinator.InitializeAsync();

            Assert.That(succeeded, Is.False);
            Assert.That(coordinator.State, Is.EqualTo(CrashlyticsInitializationState.Failed));
            Assert.That(coordinator.BufferedReporter.BufferedCount, Is.EqualTo(0));
        }

        [Test]
        public async Task InitializeAsync_ConcurrentCalls_CoalesceSingleBackendCall()
        {
            var tcs = new TaskCompletionSource<ICrashReporter?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var fake = new FakeCrashReporter();
            var backend = new ScriptedBackend(_ => new ValueTask<ICrashReporter?>(tcs.Task));
            var coordinator = new CrashlyticsCoordinator(backend);

            var task1 = coordinator.InitializeAsync().AsTask();
            var task2 = coordinator.InitializeAsync().AsTask();

            Assert.That(coordinator.State, Is.EqualTo(CrashlyticsInitializationState.Initializing));
            Assert.That(backend.CallCount, Is.EqualTo(1));

            tcs.SetResult(fake);
            var results = await Task.WhenAll(task1, task2);

            Assert.That(results, Is.EqualTo(_expectedTwoTrues));
            Assert.That(coordinator.AttemptCount, Is.EqualTo(1));
        }

        [Test]
        public async Task InitializeAsync_CallerCancellation_CancelsWaiterWithoutBlockingSharedInit()
        {
            var tcs = new TaskCompletionSource<ICrashReporter?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var fake = new FakeCrashReporter();
            var backend = new ScriptedBackend(_ => new ValueTask<ICrashReporter?>(tcs.Task));
            var coordinator = new CrashlyticsCoordinator(backend);
            using var cts = new CancellationTokenSource();

            var waiter = coordinator.InitializeAsync(cts.Token).AsTask();
            cts.Cancel();

            Assert.ThrowsAsync<TaskCanceledException>(async () => await waiter);

            tcs.SetResult(fake);
            var second = await coordinator.InitializeAsync();
            Assert.That(second, Is.True);
        }

        [Test]
        public async Task StartInBackground_DoesNotBlockCallerAndCompletesAsynchronously()
        {
            var tcs = new TaskCompletionSource<ICrashReporter?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var fake = new FakeCrashReporter();
            var backend = new ScriptedBackend(_ => new ValueTask<ICrashReporter?>(tcs.Task));
            var coordinator = new CrashlyticsCoordinator(backend);
            var completed = new TaskCompletionSource<CrashlyticsInitializationState>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            coordinator.StateChanged += state =>
            {
                if (state == CrashlyticsInitializationState.Succeeded)
                    completed.TrySetResult(state);
            };

            coordinator.Reporter.Log("early");
            coordinator.StartInBackground();

            Assert.That(coordinator.State, Is.EqualTo(CrashlyticsInitializationState.Initializing));

            tcs.SetResult(fake);
            var finalState = await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.That(finalState, Is.EqualTo(CrashlyticsInitializationState.Succeeded));
            Assert.That(fake.Logs, Is.EqualTo(_expectedEarlyLogs));
        }

        private sealed class ScriptedBackend : ICrashlyticsBackend
        {
            private readonly Func<CancellationToken, ValueTask<ICrashReporter?>> _handler;
            private int _callCount;

            public ScriptedBackend(Func<CancellationToken, ValueTask<ICrashReporter?>> handler)
            {
                _handler = handler;
            }

            public int CallCount => Volatile.Read(ref _callCount);

            public ValueTask<ICrashReporter?> InitializeAsync(CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref _callCount);
                return _handler(cancellationToken);
            }
        }
    }
}
