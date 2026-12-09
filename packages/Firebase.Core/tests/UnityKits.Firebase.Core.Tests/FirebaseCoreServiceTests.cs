using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Firebase.Core.Tests
{
    public sealed class FirebaseCoreServiceTests
    {
        private static readonly string[] _expectedSuccessNotifications =
        {
            "state:Initializing",
            "stats:Initializing",
            "state:Ready",
            "initialized",
            "stats:Ready",
            "onReady",
        };

        private static readonly string[] _expectedFailureNotifications =
        {
            "state:Initializing",
            "stats:Initializing",
            "failureHandler",
            "state:Failed",
            "failed",
            "stats:Failed",
        };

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
                OnCheckDependencies = (_, ct) =>
                {
                    var tcs = new TaskCompletionSource<FirebaseDependencyStatus>(
                        TaskCreationOptions.RunContinuationsAsynchronously
                    );
                    var registration = ct.Register(() => tcs.TrySetCanceled(ct));
                    tcs.Task.ContinueWith(
                        static (_, state) => ((CancellationTokenRegistration)state!).Dispose(),
                        registration,
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default
                    );
                    return new ValueTask<FirebaseDependencyStatus>(tcs.Task);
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

        [Test]
        public async Task EnsureInitializedAsync_CompletesAfterAllEventsAndOnReadyCallbacks()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) => new ValueTask<FirebaseDependencyStatus>(gate.Task),
            };

            var observed = new List<string>();
            using var core = FirebaseCore
                .Create(backend)
                .OnStateChanged(state => observed.Add($"state:{state}"))
                .OnInitialized(_ => observed.Add("initialized"))
                .OnStatsChanged(stats => observed.Add($"stats:{stats.State}"))
                .Build();
            using var sub = core.OnReady(() => observed.Add("onReady"));

            var initTask = core.EnsureInitializedAsync().AsTask();
            gate.SetResult(FirebaseDependencyStatus.Available);
            var result = await initTask;

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(observed, Is.EqualTo(_expectedSuccessNotifications));
        }

        [Test]
        public async Task EnsureInitializedAsync_FailureCompletesAfterFailureHandlerAndEvents()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) => new ValueTask<FirebaseDependencyStatus>(gate.Task),
            };

            var observed = new List<string>();
            using var core = FirebaseCore
                .Create(backend)
                .WithFailureHandler(_ => observed.Add("failureHandler"))
                .OnStateChanged(state => observed.Add($"state:{state}"))
                .OnInitializationFailed(_ => observed.Add("failed"))
                .OnStatsChanged(stats => observed.Add($"stats:{stats.State}"))
                .Build();

            var initTask = core.EnsureInitializedAsync().AsTask();
            gate.SetResult(FirebaseDependencyStatus.UnavailableDisabled);
            var result = await initTask;

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(observed, Is.EqualTo(_expectedFailureNotifications));
        }

        [Test]
        public async Task Dispose_DuringInFlightInitialization_CancelsAndSuppressesNotifications()
        {
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) => new ValueTask<FirebaseDependencyStatus>(gate.Task),
            };

            var postDisposeNotifications = 0;
            var disposed = false;
            var core = FirebaseCore
                .Create(backend)
                .WithFailureHandler(_ =>
                {
                    if (disposed)
                    {
                        postDisposeNotifications++;
                    }
                })
                .OnStateChanged(_ =>
                {
                    if (disposed)
                    {
                        postDisposeNotifications++;
                    }
                })
                .OnInitialized(_ =>
                {
                    if (disposed)
                    {
                        postDisposeNotifications++;
                    }
                })
                .OnInitializationFailed(_ =>
                {
                    if (disposed)
                    {
                        postDisposeNotifications++;
                    }
                })
                .OnStatsChanged(_ =>
                {
                    if (disposed)
                    {
                        postDisposeNotifications++;
                    }
                })
                .Build();
            using var sub = core.OnReady(() => postDisposeNotifications++);

            var initTask = core.EnsureInitializedAsync().AsTask();

            disposed = true;
            core.Dispose();

            var result = await initTask;

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.Disabled));
            Assert.That(core.IsDisposed, Is.True);
            Assert.That(core.IsReady, Is.False);
            Assert.That(core.State, Is.EqualTo(FirebaseInitState.Failed));
            Assert.That(postDisposeNotifications, Is.EqualTo(0));
        }

        [Test]
        public async Task Dispose_DuringBackendCompletionBeforeLock_SuppressesReadyTransition()
        {
            FirebaseCoreService? core = null;
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) =>
                    new ValueTask<FirebaseDependencyStatus>(FirebaseDependencyStatus.Available),
                OnEnsureAppCreated = (_, _) =>
                {
                    core!.Dispose();
                    return new ValueTask<bool>(true);
                },
            };

            var initializedCalled = false;
            var readyCalled = false;
            core = FirebaseCore.Create(backend).OnInitialized(_ => initializedCalled = true).Build();
            using var sub = core.OnReady(() => readyCalled = true);

            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.Disabled));
            Assert.That(core.IsDisposed, Is.True);
            Assert.That(core.IsReady, Is.False);
            Assert.That(core.State, Is.Not.EqualTo(FirebaseInitState.Ready));
            Assert.That(initializedCalled, Is.False);
            Assert.That(readyCalled, Is.False);
        }

        [Test]
        public async Task Dispose_AfterReady_MarksNotReadyReturnsDisabledAndSkipsOnReady()
        {
            var backend = new FakeFirebaseBackend();
            var core = FirebaseCore.Create(backend).Build();

            var initial = await core.EnsureInitializedAsync();
            Assert.That(initial.IsSuccess, Is.True);
            Assert.That(core.IsReady, Is.True);

            core.Dispose();

            Assert.That(core.IsDisposed, Is.True);
            Assert.That(core.IsReady, Is.False);

            var afterDispose = await core.EnsureInitializedAsync();
            Assert.That(afterDispose.IsSuccess, Is.False);
            Assert.That(afterDispose.FailureReason, Is.EqualTo(FirebaseInitFailureReason.Disabled));
            Assert.That(await core.WaitUntilReadyAsync(), Is.False);

            var onReadyCalled = false;
            using var sub = core.OnReady(() => onReadyCalled = true);
            Assert.That(onReadyCalled, Is.False);
        }

        [Test]
        public async Task Dispose_CalledMultipleTimes_IsIdempotent()
        {
            var idle = FirebaseCore.Create(new FakeFirebaseBackend()).Build();
            Assert.DoesNotThrow(() =>
            {
                idle.Dispose();
                idle.Dispose();
            });

            var ready = FirebaseCore.Create(new FakeFirebaseBackend()).Build();
            await ready.EnsureInitializedAsync();
            Assert.DoesNotThrow(() =>
            {
                ready.Dispose();
                ready.Dispose();
            });

            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var inFlight = FirebaseCore
                .Create(
                    new FakeFirebaseBackend
                    {
                        OnCheckDependencies = (_, _) => new ValueTask<FirebaseDependencyStatus>(gate.Task),
                    }
                )
                .Build();
            var runTask = inFlight.EnsureInitializedAsync().AsTask();
            Assert.DoesNotThrow(() =>
            {
                inFlight.Dispose();
                inFlight.Dispose();
            });
            var result = await runTask;
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.Disabled));
        }

        [Test]
        public async Task Timeout_WhenCheckDependenciesIgnoresCancellationToken_TimesOutAndObservesFault()
        {
            var hanging = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) => new ValueTask<FirebaseDependencyStatus>(hanging.Task),
            };

            using var core = FirebaseCore.Create(backend).WithTimeout(TimeSpan.FromMilliseconds(30)).Build();
            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.TimedOut));
            Assert.That(core.State, Is.EqualTo(FirebaseInitState.Failed));

            var unobserved = new List<Exception>();
            EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, args) =>
            {
                unobserved.Add(args.Exception);
                args.SetObserved();
            };

            TaskScheduler.UnobservedTaskException += handler;
            try
            {
                hanging.SetException(new InvalidOperationException("Detached fault"));
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }
            finally
            {
                TaskScheduler.UnobservedTaskException -= handler;
            }

            Assert.That(unobserved, Is.Empty);
        }

        [Test]
        public async Task Timeout_WhenEnsureAppCreatedIgnoresCancellationToken_TimesOut()
        {
            var hanging = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var backend = new FakeFirebaseBackend { OnEnsureAppCreated = (_, _) => new ValueTask<bool>(hanging.Task) };

            using var core = FirebaseCore.Create(backend).WithTimeout(TimeSpan.FromMilliseconds(30)).Build();
            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.TimedOut));
            Assert.That(core.State, Is.EqualTo(FirebaseInitState.Failed));
        }

        [Test]
        public async Task CheckDependencies_ExternalOperationCanceledException_ClassifiedAsDependencyCheckFailed()
        {
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) => throw new OperationCanceledException("Backend internal cancel"),
            };

            using var core = FirebaseCore.Create(backend).WithTimeout(TimeSpan.FromSeconds(5)).Build();
            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.DependencyCheckFailed));
            Assert.That(result.Exception, Is.TypeOf<OperationCanceledException>());
            Assert.That(result.Attempts, Is.EqualTo(1));
        }

        [Test]
        public async Task EnsureAppCreated_ExternalOperationCanceledException_ClassifiedAsAppCreationFailed()
        {
            var backend = new FakeFirebaseBackend
            {
                OnEnsureAppCreated = (_, _) => throw new OperationCanceledException("App internal cancel"),
            };

            using var core = FirebaseCore.Create(backend).WithTimeout(TimeSpan.FromSeconds(5)).Build();
            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.AppCreationFailed));
            Assert.That(result.Exception, Is.TypeOf<OperationCanceledException>());
        }

        [Test]
        public async Task NonRetryableException_FailsImmediatelyWithoutRetrying()
        {
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) => throw new ArgumentException("Fatal misconfiguration"),
            };

            using var core = FirebaseCore.Create(backend).WithMaxRetryAttempts(5).WithRetryDelay(TimeSpan.Zero).Build();

            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.DependencyCheckFailed));
            Assert.That(result.Attempts, Is.EqualTo(1));
            Assert.That(result.Exception, Is.TypeOf<ArgumentException>());
            Assert.That(backend.CheckCallCount, Is.EqualTo(1));
        }

        [Test]
        public async Task CustomRetryPredicate_RetriesMatchingExceptionAndStopsOnNonMatching()
        {
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (attempt, _) =>
                {
                    if (attempt == 1)
                    {
                        throw new TimeoutException("Retryable timeout");
                    }

                    throw new InvalidOperationException("Non-retryable under custom predicate");
                },
            };

            using var core = FirebaseCore
                .Create(backend)
                .WithMaxRetryAttempts(5)
                .WithRetryDelay(TimeSpan.Zero)
                .WithRetryPredicate(ex => ex is TimeoutException)
                .Build();

            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.DependencyCheckFailed));
            Assert.That(result.Attempts, Is.EqualTo(2));
            Assert.That(result.Exception, Is.TypeOf<InvalidOperationException>());
        }

        [Test]
        public async Task EnsureAppCreated_ThrowsException_ReturnsAppCreationFailedWithException()
        {
            var backend = new FakeFirebaseBackend
            {
                OnEnsureAppCreated = (_, _) => throw new InvalidOperationException("App creation boom"),
            };

            using var core = FirebaseCore.Create(backend).Build();
            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.AppCreationFailed));
            Assert.That(result.DependencyStatus, Is.EqualTo(FirebaseDependencyStatus.Available));
            Assert.That(result.Exception, Is.TypeOf<InvalidOperationException>());
        }

        [Test]
        public async Task DelayProvider_DisposedDuringRetryDelay_ReturnsDisabled()
        {
            var delayEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var delayGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) => throw new InvalidOperationException("Transient"),
            };

            var core = FirebaseCore
                .Create(backend)
                .WithMaxRetryAttempts(3)
                .WithDelayProvider(
                    (_, _) =>
                    {
                        delayEntered.TrySetResult(true);
                        return delayGate.Task;
                    }
                )
                .Build();

            var initTask = core.EnsureInitializedAsync().AsTask();
            await delayEntered.Task;

            core.Dispose();
            var result = await initTask;

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.Disabled));
            Assert.That(core.IsDisposed, Is.True);
        }

        [Test]
        public async Task DelayProvider_TimeoutDuringRetryDelay_ReturnsTimedOut()
        {
            var delayGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) => throw new InvalidOperationException("Transient"),
            };

            using var core = FirebaseCore
                .Create(backend)
                .WithMaxRetryAttempts(3)
                .WithTimeout(TimeSpan.FromMilliseconds(30))
                .WithDelayProvider((_, _) => delayGate.Task)
                .Build();

            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.TimedOut));
        }

        [Test]
        public async Task DelayProvider_ExternalOperationCanceledException_ClassifiedAsFailureNotTimedOut()
        {
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) => throw new InvalidOperationException("Transient"),
            };

            using var core = FirebaseCore
                .Create(backend)
                .WithMaxRetryAttempts(3)
                .WithTimeout(TimeSpan.FromSeconds(5))
                .WithDelayProvider((_, _) => throw new OperationCanceledException("Delay internal cancel"))
                .Build();

            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.DependencyCheckFailed));
            Assert.That(result.Exception, Is.TypeOf<OperationCanceledException>());
        }

        [Test]
        public async Task EnsureInitializedAsync_ConcurrentMultiThreadedCalls_ExecutesBackendOnce()
        {
            const int callerCount = 16;
            var gate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) => new ValueTask<FirebaseDependencyStatus>(gate.Task),
            };

            using var core = FirebaseCore.Create(backend).Build();
            using var startSignal = new ManualResetEventSlim(false);

            var callers = new Task<FirebaseInitResult>[callerCount];
            for (var i = 0; i < callerCount; i++)
            {
                callers[i] = Task.Run(async () =>
                {
                    startSignal.Wait();
                    return await core.EnsureInitializedAsync();
                });
            }

            startSignal.Set();

            while (core.GetStats().TotalRuns == 0 || core.GetStats().DedupHits < callerCount - 1)
            {
                await Task.Yield();
            }

            gate.SetResult(FirebaseDependencyStatus.Available);
            var results = await Task.WhenAll(callers);

            for (var i = 0; i < callerCount; i++)
            {
                Assert.That(results[i].IsSuccess, Is.True);
                Assert.That(results[i], Is.EqualTo(results[0]));
            }

            Assert.That(backend.CheckCallCount, Is.EqualTo(1));
            Assert.That(backend.CreateAppCallCount, Is.EqualTo(1));
            var stats = core.GetStats();
            Assert.That(stats.TotalRuns, Is.EqualTo(1));
            Assert.That(stats.DedupHits, Is.EqualTo(callerCount - 1));
        }

        [Test]
        public async Task OnReady_WhenAlreadyReady_IsolatesCallbackException()
        {
            using var core = FirebaseCore.Create(new FakeFirebaseBackend()).Build();
            await core.EnsureInitializedAsync();

            Assert.DoesNotThrow(() =>
            {
                using var sub = core.OnReady(() => throw new InvalidOperationException("Sync OnReady boom"));
            });
            Assert.That(core.IsReady, Is.True);
        }

        [Test]
        public void ExecuteWhenReadyAsync_ValidatesArguments()
        {
            using var core = FirebaseCore.Create(new FakeFirebaseBackend()).Build();

            Assert.ThrowsAsync<ArgumentNullException>(async () =>
                await ((IFirebaseCore)null!).ExecuteWhenReadyAsync(() => { })
            );
            Assert.ThrowsAsync<ArgumentNullException>(async () => await core.ExecuteWhenReadyAsync((Action)null!));
            Assert.ThrowsAsync<ArgumentNullException>(async () =>
                await ((IFirebaseCore)null!).ExecuteWhenReadyAsync(_ => default)
            );
            Assert.ThrowsAsync<ArgumentNullException>(async () =>
                await core.ExecuteWhenReadyAsync((Func<CancellationToken, ValueTask>)null!)
            );
        }

        [Test]
        public async Task ExecuteWhenReadyAsync_WhenInitializationFails_DoesNotInvokeAction()
        {
            var backend = new FakeFirebaseBackend
            {
                OnCheckDependencies = (_, _) =>
                    new ValueTask<FirebaseDependencyStatus>(FirebaseDependencyStatus.UnavailableDisabled),
            };
            using var core = FirebaseCore.Create(backend).Build();

            var syncRan = false;
            var asyncRan = false;

            Assert.That(await core.ExecuteWhenReadyAsync(() => syncRan = true), Is.False);
            Assert.That(
                await core.ExecuteWhenReadyAsync(_ =>
                {
                    asyncRan = true;
                    return default;
                }),
                Is.False
            );
            Assert.That(syncRan, Is.False);
            Assert.That(asyncRan, Is.False);
        }

        [Test]
        public void ExecuteWhenReadyAsync_SyncAction_WhenCanceledAfterWaitUntilReady_ThrowsWithoutInvokingAction()
        {
            using var cts = new CancellationTokenSource();
            var stub = new CancelOnWaitFirebaseCore(cts);
            var actionRan = false;

            Assert.ThrowsAsync<OperationCanceledException>(async () =>
                await stub.ExecuteWhenReadyAsync(() => actionRan = true, cts.Token)
            );
            Assert.That(actionRan, Is.False);
        }

        private sealed class CancelOnWaitFirebaseCore : IFirebaseCore
        {
            private readonly CancellationTokenSource _cts;

            public CancelOnWaitFirebaseCore(CancellationTokenSource cts)
            {
                _cts = cts;
            }

            public FirebaseInitState State => FirebaseInitState.Ready;

            public bool IsReady => true;

            public FirebaseInitResult? LastResult => FirebaseInitResult.Succeeded(1, TimeSpan.Zero);

            public event Action<FirebaseInitState>? StateChanged
            {
                add { }
                remove { }
            }

            public event Action<FirebaseInitResult>? Initialized
            {
                add { }
                remove { }
            }

            public event Action<FirebaseInitResult>? InitializationFailed
            {
                add { }
                remove { }
            }

            public event Action<FirebaseCoreStats>? StatsChanged
            {
                add { }
                remove { }
            }

            public FirebaseCoreStats GetStats() => new(FirebaseInitState.Ready, 1, 1, 0, 0, 0, LastResult);

            public void StartBackgroundInitialization() { }

            public ValueTask<FirebaseInitResult> EnsureInitializedAsync(
                CancellationToken cancellationToken = default
            ) => new(LastResult!.Value);

            public ValueTask<bool> WaitUntilReadyAsync(CancellationToken cancellationToken = default)
            {
                _cts.Cancel();
                return new ValueTask<bool>(true);
            }

            public IDisposable OnReady(Action callback) => DisabledFirebaseCore.Instance.OnReady(callback);
        }
    }
}
