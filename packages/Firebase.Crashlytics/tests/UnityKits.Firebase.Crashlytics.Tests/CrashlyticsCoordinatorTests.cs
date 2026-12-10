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
        private static readonly CrashlyticsInitializationState[] _expectedRetryStates =
        {
            CrashlyticsInitializationState.Initializing,
            CrashlyticsInitializationState.Failed,
            CrashlyticsInitializationState.Initializing,
            CrashlyticsInitializationState.Succeeded,
        };
        private static readonly string[] _expectedBootCalls = { "Log:boot-1", "SetUserId:u-42" };
        private static readonly string[] _expectedRecoveryCalls = { "Log:after-recovery" };
        private static readonly bool[] _expectedTwoTrues = { true, true };
        private static readonly string[] _expectedEarlyLogs = { "early" };

        [Test]
        public void Constructor_NullBackend_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new CrashlyticsCoordinator(null!));
        }

        [Test]
        public async Task InitializeAsync_Success_FlushesBufferedCallsAndCachesResult()
        {
            var fake = new FakeCrashReporter();
            var backend = new ScriptedBackend(_ => new ValueTask<ICrashReporter?>(fake));
            using var coordinator = CrashlyticsBuilder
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
            Assert.That(coordinator.LastError, Is.Null);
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
            using var coordinator = new CrashlyticsCoordinator(backend);

            coordinator.Reporter.Log("discard-me");
            var first = await coordinator.InitializeAsync();

            Assert.That(first, Is.False);
            Assert.That(coordinator.IsInitialized, Is.False);
            Assert.That(coordinator.State, Is.EqualTo(CrashlyticsInitializationState.Failed));
            Assert.That(coordinator.BufferedReporter.BufferedCount, Is.EqualTo(0));
            Assert.That(coordinator.AttemptCount, Is.EqualTo(1));

            coordinator.Reporter.Log("noop-while-failed");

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
        public async Task InitializeAsync_BackendThrows_TreatedAsFailureRecordsLastErrorAndRetryable()
        {
            var fake = new FakeCrashReporter();
            var attempt = 0;
            var backend = new ScriptedBackend(_ =>
            {
                attempt++;
                if (attempt == 1)
                    throw new InvalidOperationException("network error");
                return new ValueTask<ICrashReporter?>(fake);
            });
            using var coordinator = new CrashlyticsCoordinator(backend);
            var states = new List<CrashlyticsInitializationState>();
            coordinator.StateChanged += states.Add;
            coordinator.Reporter.Log("buffered");

            var first = await coordinator.InitializeAsync();

            Assert.That(first, Is.False);
            Assert.That(coordinator.State, Is.EqualTo(CrashlyticsInitializationState.Failed));
            Assert.That(coordinator.BufferedReporter.BufferedCount, Is.EqualTo(0));
            Assert.That(coordinator.LastError, Is.TypeOf<InvalidOperationException>());

            var second = await coordinator.InitializeAsync();

            Assert.That(second, Is.True);
            Assert.That(coordinator.State, Is.EqualTo(CrashlyticsInitializationState.Succeeded));
            Assert.That(coordinator.LastError, Is.Null);
            Assert.That(states, Is.EqualTo(_expectedRetryStates));
        }

        [Test]
        public async Task InitializeAsync_StateChangedListenerThrows_DoesNotHangAndNotifiesOtherListeners()
        {
            var fake = new FakeCrashReporter();
            var backend = new ScriptedBackend(_ => new ValueTask<ICrashReporter?>(fake));
            using var coordinator = new CrashlyticsCoordinator(backend);
            var states = new List<CrashlyticsInitializationState>();
            coordinator.StateChanged += _ => throw new InvalidOperationException("listener boom");
            coordinator.StateChanged += states.Add;

            var succeeded = await coordinator.InitializeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

            Assert.That(succeeded, Is.True);
            Assert.That(coordinator.State, Is.EqualTo(CrashlyticsInitializationState.Succeeded));
            Assert.That(states, Is.EqualTo(_expectedSuccessStates));
        }

        [Test]
        public async Task InitializeAsync_ConcurrentCalls_CoalesceSingleBackendCall()
        {
            var tcs = new TaskCompletionSource<ICrashReporter?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var fake = new FakeCrashReporter();
            var backend = new ScriptedBackend(_ => new ValueTask<ICrashReporter?>(tcs.Task));
            using var coordinator = new CrashlyticsCoordinator(backend);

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
        public async Task InitializeAsync_CallerCancellation_CancelsWaiterWithMatchingTokenWithoutBlockingSharedInit()
        {
            var tcs = new TaskCompletionSource<ICrashReporter?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var fake = new FakeCrashReporter();
            var backend = new ScriptedBackend(_ => new ValueTask<ICrashReporter?>(tcs.Task));
            using var coordinator = new CrashlyticsCoordinator(backend);
            using var cts = new CancellationTokenSource();

            var waiter = coordinator.InitializeAsync(cts.Token).AsTask();
            cts.Cancel();

            var exception = Assert.ThrowsAsync<TaskCanceledException>(async () => await waiter);
            Assert.That(exception!.CancellationToken, Is.EqualTo(cts.Token));

            tcs.SetResult(fake);
            var second = await coordinator.InitializeAsync();
            Assert.That(second, Is.True);
            Assert.That(backend.CallCount, Is.EqualTo(1));
            Assert.That(coordinator.AttemptCount, Is.EqualTo(1));
        }

        [Test]
        public async Task InitializeAsync_PreCanceledToken_ThrowsBeforeInitAndReturnsTrueAfterSucceeded()
        {
            var fake = new FakeCrashReporter();
            var backend = new ScriptedBackend(_ => new ValueTask<ICrashReporter?>(fake));
            using var coordinator = new CrashlyticsCoordinator(backend);
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var exception = Assert.ThrowsAsync<TaskCanceledException>(async () =>
                await coordinator.InitializeAsync(cts.Token)
            );
            Assert.That(exception!.CancellationToken, Is.EqualTo(cts.Token));
            Assert.That(coordinator.State, Is.EqualTo(CrashlyticsInitializationState.Uninitialized));
            Assert.That(coordinator.AttemptCount, Is.EqualTo(0));

            Assert.That(await coordinator.InitializeAsync(), Is.True);
            Assert.That(await coordinator.InitializeAsync(cts.Token), Is.True);
        }

        [Test]
        public async Task StartInBackground_DoesNotBlockCallerAndCompletesAsynchronously()
        {
            var tcs = new TaskCompletionSource<ICrashReporter?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var fake = new FakeCrashReporter();
            var backend = new ScriptedBackend(_ => new ValueTask<ICrashReporter?>(tcs.Task));
            using var coordinator = new CrashlyticsCoordinator(backend);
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

        [Test]
        public async Task StartInBackground_WhenBackendThrows_TransitionsToFailedWithoutUnhandledException()
        {
            var backend = new ScriptedBackend(_ => throw new InvalidOperationException("bg error"));
            using var coordinator = new CrashlyticsCoordinator(backend);
            var failed = new TaskCompletionSource<CrashlyticsInitializationState>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            coordinator.StateChanged += state =>
            {
                if (state == CrashlyticsInitializationState.Failed)
                    failed.TrySetResult(state);
            };

            coordinator.StartInBackground();

            var finalState = await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(finalState, Is.EqualTo(CrashlyticsInitializationState.Failed));
            Assert.That(coordinator.LastError, Is.TypeOf<InvalidOperationException>());
        }

        [Test]
        public async Task Dispose_CancelsInFlightBackendAndIsIdempotent()
        {
            var backendEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var backendCanceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var backend = new ScriptedBackend(async ct =>
            {
                backendEntered.TrySetResult(true);
                var cancelTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using (ct.Register(() => cancelTcs.TrySetCanceled(ct)))
                {
                    try
                    {
                        await cancelTcs.Task.ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        backendCanceled.TrySetResult(true);
                        throw;
                    }
                }

                return new FakeCrashReporter();
            });

            var coordinator = new CrashlyticsCoordinator(backend);
            var initTask = coordinator.InitializeAsync().AsTask();
            await backendEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            coordinator.Dispose();
            coordinator.Dispose();

            Assert.That(await backendCanceled.Task.WaitAsync(TimeSpan.FromSeconds(5)), Is.True);
            Assert.That(await initTask.WaitAsync(TimeSpan.FromSeconds(5)), Is.False);
            Assert.That(coordinator.IsInitialized, Is.False);
            Assert.That(await coordinator.InitializeAsync(), Is.False);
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
