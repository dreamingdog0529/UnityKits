using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Firebase.Core.Tests
{
    public sealed class FirebaseCoreServiceTests
    {
        [Test]
        public async Task StartBackgroundInitialization_ReturnsImmediatelyWithoutBlocking()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) => new ValueTask<FirebaseDependencyStatus>(gate.Task),
            };

            using var core = FirebaseCore.Create(backend).Build();

            Assert.That(core.State, Is.EqualTo(FirebaseInitState.NotStarted));

            core.StartBackgroundInitialization();

            Assert.That(core.State, Is.EqualTo(FirebaseInitState.Initializing));
            Assert.That(core.IsReady, Is.False);
            Assert.That(backend.CheckCallCount, Is.EqualTo(1));

            var waitTask = core.EnsureInitializedAsync();
            Assert.That(waitTask.IsCompleted, Is.False);

            gate.SetResult(FirebaseDependencyStatus.Available);
            var result = await waitTask;

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(core.IsReady, Is.True);
            Assert.That(core.State, Is.EqualTo(FirebaseInitState.Ready));
            Assert.That(backend.CheckCallCount, Is.EqualTo(1));
            Assert.That(backend.CreateAppCallCount, Is.EqualTo(1));
        }

        [Test]
        public async Task EnsureInitializedAsync_DeduplicatesConcurrentCalls_AndCachesSuccess()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) => new ValueTask<FirebaseDependencyStatus>(gate.Task),
            };

            using var core = FirebaseCore.Create(backend).Build();

            var t1 = core.EnsureInitializedAsync().AsTask();
            var t2 = core.EnsureInitializedAsync().AsTask();
            var t3 = core.EnsureInitializedAsync().AsTask();

            gate.SetResult(FirebaseDependencyStatus.Available);
            var results = await Task.WhenAll(t1, t2, t3);

            Assert.That(results[0].IsSuccess, Is.True);
            Assert.That(results[1], Is.EqualTo(results[0]));
            Assert.That(results[2], Is.EqualTo(results[0]));
            Assert.That(backend.CheckCallCount, Is.EqualTo(1));
            Assert.That(backend.CreateAppCallCount, Is.EqualTo(1));

            var cached = core.EnsureInitializedAsync();
            Assert.That(cached.IsCompletedSuccessfully, Is.True);
            Assert.That(await cached, Is.EqualTo(results[0]));

            var stats = core.GetStats();
            Assert.That(stats.TotalRuns, Is.EqualTo(1));
            Assert.That(stats.DedupHits, Is.EqualTo(2));
            Assert.That(stats.CacheHits, Is.EqualTo(1));
            Assert.That(stats.TotalFailures, Is.EqualTo(0));
        }

        [Test]
        public async Task EnsureInitializedAsync_CallerCancellation_DoesNotCancelSharedInitialization()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) => new ValueTask<FirebaseDependencyStatus>(gate.Task),
            };

            using var core = FirebaseCore.Create(backend).Build();
            using var callerCts = new CancellationTokenSource();

            var canceledWaiter = core.EnsureInitializedAsync(callerCts.Token).AsTask();
            var otherWaiter = core.EnsureInitializedAsync().AsTask();

            callerCts.Cancel();
            Assert.ThrowsAsync<OperationCanceledException>(async () => await canceledWaiter);

            gate.SetResult(FirebaseDependencyStatus.Available);
            var result = await otherWaiter;

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(core.IsReady, Is.True);
        }

        [Test]
        public async Task RetryOnInvalidOperationException_SucceedsOnThirdAttempt()
        {
            var delays = new List<TimeSpan>();
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (attempt, _) =>
                {
                    if (attempt < 3)
                    {
                        throw new InvalidOperationException($"Not ready yet ({attempt})");
                    }

                    return new ValueTask<FirebaseDependencyStatus>(FirebaseDependencyStatus.Available);
                },
            };

            using var core = FirebaseCore
                .Create(backend)
                .WithMaxRetryAttempts(5)
                .WithRetryDelay(TimeSpan.FromMilliseconds(250))
                .WithDelayProvider(
                    (delay, _) =>
                    {
                        delays.Add(delay);
                        return Task.CompletedTask;
                    }
                )
                .Build();

            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Attempts, Is.EqualTo(3));
            Assert.That(delays.Count, Is.EqualTo(2));
            Assert.That(delays[0], Is.EqualTo(TimeSpan.FromMilliseconds(250)));
            Assert.That(core.GetStats().TotalDependencyCheckAttempts, Is.EqualTo(3));
        }

        [Test]
        public async Task RetryExhausted_ReturnsFailedResult_AndAllowsSubsequentRetry()
        {
            var shouldFail = true;
            var failureResults = new List<FirebaseInitResult>();
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) =>
                {
                    if (shouldFail)
                    {
                        throw new InvalidOperationException("Transient failure");
                    }

                    return new ValueTask<FirebaseDependencyStatus>(FirebaseDependencyStatus.Available);
                },
            };

            using var core = FirebaseCore
                .Create(backend)
                .WithMaxRetryAttempts(3)
                .WithRetryDelay(TimeSpan.Zero)
                .WithFailureHandler(result => failureResults.Add(result))
                .Build();

            var failed = await core.EnsureInitializedAsync();

            Assert.That(failed.IsSuccess, Is.False);
            Assert.That(failed.FailureReason, Is.EqualTo(FirebaseInitFailureReason.DependencyCheckFailed));
            Assert.That(failed.Attempts, Is.EqualTo(3));
            Assert.That(failed.Exception, Is.TypeOf<InvalidOperationException>());
            Assert.That(core.State, Is.EqualTo(FirebaseInitState.Failed));
            Assert.That(failureResults.Count, Is.EqualTo(1));

            shouldFail = false;
            var recovered = await core.EnsureInitializedAsync();

            Assert.That(recovered.IsSuccess, Is.True);
            Assert.That(core.State, Is.EqualTo(FirebaseInitState.Ready));
            Assert.That(core.GetStats().TotalRuns, Is.EqualTo(2));
            Assert.That(core.GetStats().TotalFailures, Is.EqualTo(1));
        }

        [Test]
        public async Task DependencyUnavailable_FailsWithoutCreatingApp()
        {
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) =>
                    new ValueTask<FirebaseDependencyStatus>(FirebaseDependencyStatus.UnavailableUpdateRequired),
            };

            using var core = FirebaseCore.Create(backend).Build();
            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.DependencyUnavailable));
            Assert.That(result.DependencyStatus, Is.EqualTo(FirebaseDependencyStatus.UnavailableUpdateRequired));
            Assert.That(backend.CreateAppCallCount, Is.EqualTo(0));
        }

        [Test]
        public async Task AppCreationFailure_ReturnsAppCreationFailed()
        {
            var backend = new FakeFirebaseBackend { OnEnsureAppCreated = (_, _) => new ValueTask<bool>(false) };

            using var core = FirebaseCore.Create(backend).Build();
            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.AppCreationFailed));
            Assert.That(result.DependencyStatus, Is.EqualTo(FirebaseDependencyStatus.Available));
        }

        [Test]
        public async Task Timeout_FailsSafelyWithTimedOutReason()
        {
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = async (_, ct) =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), ct);
                    return FirebaseDependencyStatus.Available;
                },
            };

            using var core = FirebaseCore.Create(backend).WithTimeout(TimeSpan.FromMilliseconds(30)).Build();
            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.TimedOut));
            Assert.That(core.State, Is.EqualTo(FirebaseInitState.Failed));
        }

        [Test]
        public async Task OnReady_InvokesWhenInitialized_ImmediatelyWhenAlreadyReady_AndHonorsDispose()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) => new ValueTask<FirebaseDependencyStatus>(gate.Task),
            };

            using var core = FirebaseCore.Create(backend).Build();

            var invoked1 = 0;
            var invoked2 = 0;
            var invoked3 = 0;

            using var sub1 = core.OnReady(() => invoked1++);
            var sub2 = core.OnReady(() => invoked2++);
            sub2.Dispose();

            core.StartBackgroundInitialization();
            gate.SetResult(FirebaseDependencyStatus.Available);
            await core.WaitUntilReadyAsync();

            Assert.That(invoked1, Is.EqualTo(1));
            Assert.That(invoked2, Is.EqualTo(0));

            using var sub3 = core.OnReady(() => invoked3++);
            Assert.That(invoked3, Is.EqualTo(1));
        }

        [Test]
        public async Task ExecuteWhenReadyAsync_RunsOnlyWhenReady()
        {
            var backend = new FakeFirebaseBackend();
            using var core = FirebaseCore.Create(backend).Build();

            var syncRan = false;
            var asyncRan = false;

            Assert.That(await core.ExecuteWhenReadyAsync(() => syncRan = true), Is.True);
            Assert.That(
                await core.ExecuteWhenReadyAsync(_ =>
                {
                    asyncRan = true;
                    return default;
                }),
                Is.True
            );
            Assert.That(syncRan, Is.True);
            Assert.That(asyncRan, Is.True);

            var disabledRan = false;
            Assert.That(await FirebaseCore.Disabled.ExecuteWhenReadyAsync(() => disabledRan = true), Is.False);
            Assert.That(disabledRan, Is.False);
        }

        [Test]
        public async Task AutoStart_AndBuilderEventHandlers_WorkCorrectly()
        {
            var states = new List<FirebaseInitState>();
            FirebaseInitResult? initResult = null;
            var statsCount = 0;

            var backend = new FakeFirebaseBackend();
            using var core = FirebaseCore
                .Create(backend)
                .OnStateChanged(s => states.Add(s))
                .OnInitialized(r => initResult = r)
                .OnStatsChanged(_ => statsCount++)
                .AutoStart()
                .Build();

            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(initResult, Is.EqualTo(result));
            Assert.That(states, Is.EqualTo(new[] { FirebaseInitState.Initializing, FirebaseInitState.Ready }));
            Assert.That(statsCount, Is.GreaterThanOrEqualTo(2));
        }

        [Test]
        public async Task FailingEventListener_DoesNotBreakOtherListenersOrState()
        {
            var secondCalled = false;
            var backend = new FakeFirebaseBackend();
            using var core = FirebaseCore.Create(backend).Build();

            core.Initialized += _ => throw new InvalidOperationException("Listener boom");
            core.Initialized += _ => secondCalled = true;

            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(core.IsReady, Is.True);
            Assert.That(secondCalled, Is.True);
        }

        [Test]
        public async Task Dispose_CancelsFutureInitialization()
        {
            var backend = new FakeFirebaseBackend();
            var core = FirebaseCore.Create(backend).Build();
            core.Dispose();

            var result = await core.EnsureInitializedAsync();
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.Disabled));
            Assert.That(core.IsDisposed, Is.True);
        }

        [Test]
        public void Builder_ValidatesArguments()
        {
            var backend = new FakeFirebaseBackend();
            Assert.Throws<ArgumentNullException>(() => FirebaseCore.Create(null!));
            Assert.Throws<ArgumentOutOfRangeException>(() => FirebaseCore.Create(backend).WithMaxRetryAttempts(0));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                FirebaseCore.Create(backend).WithRetryDelay(TimeSpan.FromMilliseconds(-1))
            );
            Assert.Throws<ArgumentOutOfRangeException>(() => FirebaseCore.Create(backend).WithTimeout(TimeSpan.Zero));
            Assert.Throws<ArgumentNullException>(() => FirebaseCore.Create(backend).WithRetryPredicate(null!));
            Assert.Throws<ArgumentNullException>(() => FirebaseCore.Create(backend).WithDelayProvider(null!));
            Assert.Throws<ArgumentNullException>(() => FirebaseCore.Create(backend).OnStateChanged(null!));
            Assert.Throws<ArgumentNullException>(() => FirebaseCore.Create(backend).OnInitialized(null!));
            Assert.Throws<ArgumentNullException>(() => FirebaseCore.Create(backend).OnInitializationFailed(null!));
            Assert.Throws<ArgumentNullException>(() => FirebaseCore.Create(backend).OnStatsChanged(null!));
        }
    }
}
