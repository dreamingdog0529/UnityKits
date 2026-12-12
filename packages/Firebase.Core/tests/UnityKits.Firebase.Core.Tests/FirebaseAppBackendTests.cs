using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Firebase;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Firebase.Core.App;
using UnityKits.Firebase.Core.Tests.StandIns;

namespace UnityKits.Firebase.Core.Tests
{
    [TestFixture]
    [NonParallelizable]
    public sealed class FirebaseAppBackendTests
    {
        private const int DetachedTaskCollectMaxAttempts = 500;
        private const int DetachedTaskCollectIntervalMilliseconds = 10;

        [SetUp]
        public void SetUp()
        {
            FirebaseAppSdkStandIn.Reset();
            InvokeResetDefault();
        }

        [TearDown]
        public void TearDown()
        {
            FirebaseAppSdkStandIn.Reset();
            InvokeResetDefault();
        }

        [TestCase("")]
        [TestCase(" ")]
        [TestCase("\t\r\n")]
        public void Constructor_BlankAppName_ThrowsArgumentException(string appName)
        {
            var options = new AppOptions { ProjectId = "test-project" };

            var ex = Assert.Throws<ArgumentException>(() => new FirebaseAppBackend(options, appName));
            Assert.That(ex!.ParamName, Is.EqualTo("appName"));
        }

        [Test]
        public void Constructor_AppNameWithoutOptions_ThrowsArgumentNullException()
        {
            var ex = Assert.Throws<ArgumentNullException>(() =>
                new FirebaseAppBackend(options: null, appName: "secondary")
            );
            Assert.That(ex!.ParamName, Is.EqualTo("options"));
        }

        [Test]
        public void Constructor_ValidArguments_Succeeds()
        {
            var options = new AppOptions { ProjectId = "test-project" };

            Assert.DoesNotThrow(() => _ = new FirebaseAppBackend());
            Assert.DoesNotThrow(() => _ = new FirebaseAppBackend(options));
            Assert.DoesNotThrow(() =>
                _ = new FirebaseAppBackend(options, "secondary", global::Firebase.LogLevel.Debug)
            );
        }

        [Test]
        public void CheckAndFixDependenciesAsync_PreCanceledToken_ThrowsWithoutCallingSdk()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var backend = new FirebaseAppBackend();

            Assert.ThrowsAsync<OperationCanceledException>(async () =>
                await backend.CheckAndFixDependenciesAsync(cts.Token)
            );
            Assert.That(FirebaseAppSdkStandIn.CheckDependenciesCallCount, Is.EqualTo(0));
        }

        [Test]
        public async Task CheckAndFixDependenciesAsync_SynchronousCompletion_ReturnsMappedStatus()
        {
            FirebaseAppSdkStandIn.CheckDependenciesHandler = () =>
                Task.FromResult(DependencyStatus.UnavailableUpdating);
            var backend = new FirebaseAppBackend();

            var status = await backend.CheckAndFixDependenciesAsync();

            Assert.That(status, Is.EqualTo(FirebaseDependencyStatus.UnavailableUpdating));
            Assert.That(FirebaseAppSdkStandIn.CheckDependenciesCallCount, Is.EqualTo(1));
        }

        [Test]
        public async Task CheckAndFixDependenciesAsync_AsyncCompletionWithCancelableToken_ReturnsMappedStatus()
        {
            var tcs = new TaskCompletionSource<DependencyStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
            FirebaseAppSdkStandIn.CheckDependenciesHandler = () => tcs.Task;
            var backend = new FirebaseAppBackend();
            using var cts = new CancellationTokenSource();

            var checkTask = backend.CheckAndFixDependenciesAsync(cts.Token).AsTask();
            Assert.That(checkTask.IsCompleted, Is.False);

            tcs.SetResult(DependencyStatus.UnavailableUpdaterequired);
            var status = await checkTask.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.That(status, Is.EqualTo(FirebaseDependencyStatus.UnavailableUpdateRequired));
            Assert.That(FirebaseAppSdkStandIn.CheckDependenciesCallCount, Is.EqualTo(1));
        }

        [Test]
        public async Task CheckAndFixDependenciesAsync_AsyncCompletionWithNonCancelableToken_ReturnsMappedStatus()
        {
            var tcs = new TaskCompletionSource<DependencyStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
            FirebaseAppSdkStandIn.CheckDependenciesHandler = () => tcs.Task;
            var backend = new FirebaseAppBackend();

            var checkTask = backend.CheckAndFixDependenciesAsync(CancellationToken.None).AsTask();
            Assert.That(checkTask.IsCompleted, Is.False);

            tcs.SetResult(DependencyStatus.Available);
            var status = await checkTask.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.That(status, Is.EqualTo(FirebaseDependencyStatus.Available));
        }

        [Test]
        public void CheckAndFixDependenciesAsync_CanceledWhilePending_DetachesAndObservesFault()
        {
            var unobserved = new List<Exception>();
            EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, args) =>
            {
                unobserved.Add(args.Exception);
                args.SetObserved();
            };

            TaskScheduler.UnobservedTaskException += handler;
            try
            {
                var weakTask = StartCancelAndFaultDetachedCheck();
                CollectUntilDead(weakTask);

                Assert.That(weakTask.IsAlive, Is.False);
            }
            finally
            {
                TaskScheduler.UnobservedTaskException -= handler;
            }

            Assert.That(unobserved, Is.Empty);
        }

        private static void CollectUntilDead(WeakReference weak)
        {
            for (var i = 0; i < DetachedTaskCollectMaxAttempts && weak.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                if (weak.IsAlive)
                {
                    Thread.Sleep(DetachedTaskCollectIntervalMilliseconds);
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference StartCancelAndFaultDetachedCheck()
        {
            var tcs = new TaskCompletionSource<DependencyStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
            FirebaseAppSdkStandIn.CheckDependenciesHandler = () => tcs.Task;
            try
            {
                var backend = new FirebaseAppBackend();
                using var cts = new CancellationTokenSource();

                var checkTask = backend.CheckAndFixDependenciesAsync(cts.Token).AsTask();
                Assert.That(checkTask.IsCompleted, Is.False);

                cts.Cancel();

                Assert.ThrowsAsync<OperationCanceledException>(async () =>
                    await checkTask.WaitAsync(TimeSpan.FromSeconds(5))
                );

                tcs.SetException(new InvalidOperationException("Detached SDK dependency check fault"));
                return new WeakReference(tcs.Task);
            }
            finally
            {
                FirebaseAppSdkStandIn.CheckDependenciesHandler = null;
            }
        }

        [TestCase(DependencyStatus.Available, FirebaseDependencyStatus.Available)]
        [TestCase(DependencyStatus.UnavailableDisabled, FirebaseDependencyStatus.UnavailableDisabled)]
        [TestCase(DependencyStatus.UnavailableInvalid, FirebaseDependencyStatus.UnavailableInvalid)]
        [TestCase(DependencyStatus.UnavilableMissing, FirebaseDependencyStatus.UnavailableMissing)]
        [TestCase(DependencyStatus.UnavailablePermission, FirebaseDependencyStatus.UnavailablePermission)]
        [TestCase(DependencyStatus.UnavailableUpdaterequired, FirebaseDependencyStatus.UnavailableUpdateRequired)]
        [TestCase(DependencyStatus.UnavailableUpdating, FirebaseDependencyStatus.UnavailableUpdating)]
        [TestCase(DependencyStatus.UnavailableOther, FirebaseDependencyStatus.UnavailableOther)]
        [TestCase((DependencyStatus)999, FirebaseDependencyStatus.Unknown)]
        public void MapDependencyStatus_MapsAllValuesIncludingUnknown(
            DependencyStatus sdkStatus,
            FirebaseDependencyStatus expected
        )
        {
            var mapped = FirebaseAppBackend.MapDependencyStatus(sdkStatus);

            Assert.That(mapped, Is.EqualTo(expected));
        }

        [Test]
        public void EnsureAppCreatedAsync_PreCanceledToken_ThrowsWithoutCallingSdk()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var backend = new FirebaseAppBackend(logLevel: global::Firebase.LogLevel.Debug);

            Assert.ThrowsAsync<OperationCanceledException>(async () => await backend.EnsureAppCreatedAsync(cts.Token));
            Assert.That(FirebaseAppSdkStandIn.DefaultInstanceReadCount, Is.EqualTo(0));
            Assert.That(FirebaseAppSdkStandIn.LogLevelSetHistory, Is.Empty);
        }

        [Test]
        public async Task EnsureAppCreatedAsync_DefaultBackend_ReturnsTrueWhenDefaultInstanceExists()
        {
            var existing = FirebaseAppSdkStandIn.CreateInstance();
            FirebaseAppSdkStandIn.DefaultInstance = existing;
            var backend = new FirebaseAppBackend();

            var created = await backend.EnsureAppCreatedAsync();

            Assert.That(created, Is.True);
            Assert.That(backend.AppInstance, Is.SameAs(existing));
            Assert.That(FirebaseAppSdkStandIn.DefaultInstanceReadCount, Is.EqualTo(1));
            Assert.That(FirebaseAppSdkStandIn.CreateWithOptionsCalls, Is.Empty);
            Assert.That(FirebaseAppSdkStandIn.CreateNamedCalls, Is.Empty);
        }

        [Test]
        public async Task EnsureAppCreatedAsync_DefaultBackend_ReturnsFalseWhenDefaultInstanceIsNull()
        {
            FirebaseAppSdkStandIn.DefaultInstance = null;
            var backend = new FirebaseAppBackend();

            var created = await backend.EnsureAppCreatedAsync();

            Assert.That(created, Is.False);
            Assert.That(backend.AppInstance, Is.Null);
            Assert.That(FirebaseAppSdkStandIn.DefaultInstanceReadCount, Is.EqualTo(1));
        }

        [Test]
        public async Task EnsureAppCreatedAsync_WithOptions_ReusesExistingDefaultInstance()
        {
            var existing = FirebaseAppSdkStandIn.CreateInstance();
            FirebaseAppSdkStandIn.DefaultInstance = existing;
            var options = new AppOptions { ProjectId = "proj-1" };
            var backend = new FirebaseAppBackend(options);

            var created = await backend.EnsureAppCreatedAsync();

            Assert.That(created, Is.True);
            Assert.That(backend.AppInstance, Is.SameAs(existing));
            Assert.That(FirebaseAppSdkStandIn.DefaultInstanceReadCount, Is.EqualTo(1));
            Assert.That(FirebaseAppSdkStandIn.CreateWithOptionsCalls, Is.Empty);
        }

        [Test]
        public async Task EnsureAppCreatedAsync_WithOptions_CreatesAppWhenDefaultInstanceIsNull()
        {
            var options = new AppOptions { ProjectId = "proj-new" };
            var backend = new FirebaseAppBackend(options);

            var created = await backend.EnsureAppCreatedAsync();

            Assert.That(created, Is.True);
            Assert.That(backend.AppInstance, Is.Not.Null);
            Assert.That(backend.AppInstance!.Options, Is.SameAs(options));
            Assert.That(FirebaseAppSdkStandIn.CreateWithOptionsCalls, Is.EqualTo(new[] { options }));
        }

        [Test]
        public async Task EnsureAppCreatedAsync_WithOptions_ReturnsFalseWhenCreateReturnsNull()
        {
            FirebaseAppSdkStandIn.CreateWithOptionsHandler = _ => null;
            var options = new AppOptions { ProjectId = "proj-null" };
            var backend = new FirebaseAppBackend(options);

            var created = await backend.EnsureAppCreatedAsync();

            Assert.That(created, Is.False);
            Assert.That(backend.AppInstance, Is.Null);
            Assert.That(FirebaseAppSdkStandIn.CreateWithOptionsCalls, Is.EqualTo(new[] { options }));
        }

        [Test]
        public async Task EnsureAppCreatedAsync_WithNameAndOptions_ReusesExistingNamedInstance()
        {
            var options = new AppOptions { ProjectId = "proj-named" };
            var existing = FirebaseAppSdkStandIn.CreateInstance("analytics", options);
            FirebaseAppSdkStandIn.RegisterNamedInstance("analytics", existing);
            var backend = new FirebaseAppBackend(options, "analytics");

            var created = await backend.EnsureAppCreatedAsync();

            Assert.That(created, Is.True);
            Assert.That(backend.AppInstance, Is.SameAs(existing));
            Assert.That(FirebaseAppSdkStandIn.GetInstanceCalls, Has.Count.EqualTo(1));
            Assert.That(FirebaseAppSdkStandIn.GetInstanceCalls[0], Is.EqualTo("analytics"));
            Assert.That(FirebaseAppSdkStandIn.CreateNamedCalls, Is.Empty);
        }

        [Test]
        public async Task EnsureAppCreatedAsync_WithNameAndOptions_CreatesNamedAppWhenMissing()
        {
            var options = new AppOptions { ProjectId = "proj-named-new" };
            var backend = new FirebaseAppBackend(options, "secondary");

            var created = await backend.EnsureAppCreatedAsync();

            Assert.That(created, Is.True);
            Assert.That(backend.AppInstance, Is.Not.Null);
            Assert.That(backend.AppInstance!.Name, Is.EqualTo("secondary"));
            Assert.That(backend.AppInstance.Options, Is.SameAs(options));
            Assert.That(FirebaseAppSdkStandIn.GetInstanceCalls, Has.Count.EqualTo(1));
            Assert.That(FirebaseAppSdkStandIn.GetInstanceCalls[0], Is.EqualTo("secondary"));
            Assert.That(FirebaseAppSdkStandIn.CreateNamedCalls, Is.EqualTo(new[] { (options, "secondary") }));
        }

        [Test]
        public async Task EnsureAppCreatedAsync_WithNameAndOptions_ReturnsFalseWhenCreateReturnsNull()
        {
            FirebaseAppSdkStandIn.CreateNamedHandler = (_, _) => null;
            var options = new AppOptions { ProjectId = "proj-named-null" };
            var backend = new FirebaseAppBackend(options, "secondary");

            var created = await backend.EnsureAppCreatedAsync();

            Assert.That(created, Is.False);
            Assert.That(backend.AppInstance, Is.Null);
            Assert.That(FirebaseAppSdkStandIn.CreateNamedCalls, Is.EqualTo(new[] { (options, "secondary") }));
        }

        [Test]
        public async Task EnsureAppCreatedAsync_WithLogLevel_AppliesLogLevelToSdk()
        {
            FirebaseAppSdkStandIn.DefaultInstance = FirebaseAppSdkStandIn.CreateInstance();
            var backend = new FirebaseAppBackend(logLevel: global::Firebase.LogLevel.Warning);

            var created = await backend.EnsureAppCreatedAsync();

            Assert.That(created, Is.True);
            Assert.That(FirebaseApp.LogLevel, Is.EqualTo(global::Firebase.LogLevel.Warning));
            Assert.That(
                FirebaseAppSdkStandIn.LogLevelSetHistory,
                Is.EqualTo(new[] { global::Firebase.LogLevel.Warning })
            );
        }

        [Test]
        public async Task EnsureAppCreatedAsync_WithoutLogLevel_DoesNotModifySdkLogLevel()
        {
            FirebaseAppSdkStandIn.DefaultInstance = FirebaseAppSdkStandIn.CreateInstance();
            FirebaseAppSdkStandIn.LogLevel = global::Firebase.LogLevel.Error;
            var backend = new FirebaseAppBackend();

            var created = await backend.EnsureAppCreatedAsync();

            Assert.That(created, Is.True);
            Assert.That(FirebaseApp.LogLevel, Is.EqualTo(global::Firebase.LogLevel.Error));
            Assert.That(FirebaseAppSdkStandIn.LogLevelSetHistory, Is.Empty);
        }

        [Test]
        public async Task CreateCore_DefaultArguments_ReusesDefaultBackend()
        {
            var defaultApp = FirebaseAppSdkStandIn.CreateInstance();
            FirebaseAppSdkStandIn.DefaultInstance = defaultApp;

            using var core = FirebaseAppBackend.CreateCore().Build();
            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(core.IsReady, Is.True);
            Assert.That(FirebaseAppBackend.Default.AppInstance, Is.SameAs(defaultApp));
        }

        [Test]
        public async Task CreateCore_CustomArguments_CreatesDedicatedBackendWithoutTouchingDefault()
        {
            var options = new AppOptions { ProjectId = "custom-project" };

            using var core = FirebaseAppBackend
                .CreateCore(options: options, appName: "custom-app", logLevel: global::Firebase.LogLevel.Debug)
                .Build();
            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(core.IsReady, Is.True);
            Assert.That(FirebaseAppBackend.Default.AppInstance, Is.Null);
            Assert.That(FirebaseApp.LogLevel, Is.EqualTo(global::Firebase.LogLevel.Debug));
            Assert.That(FirebaseAppSdkStandIn.CreateNamedCalls, Is.EqualTo(new[] { (options, "custom-app") }));
        }

        [Test]
        public async Task CreateCore_WithLogger_LogsErrorWithoutException_WhenDependencyUnavailable()
        {
            FirebaseAppSdkStandIn.CheckDependenciesHandler = () =>
                Task.FromResult(DependencyStatus.UnavailableDisabled);
            var logger = new RecordingLogger<FirebaseAppBackend>();

            using var core = FirebaseAppBackend.CreateCore(logger: logger).Build();
            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.DependencyUnavailable));
            Assert.That(logger.Entries.Count, Is.EqualTo(1));
            Assert.That(logger.Entries[0].LogLevel, Is.EqualTo(Microsoft.Extensions.Logging.LogLevel.Error));
            Assert.That(logger.Entries[0].Exception, Is.Null);
            Assert.That(logger.Entries[0].Message, Does.Contain("DependencyUnavailable"));
            Assert.That(logger.Entries[0].Message, Does.Contain("UnavailableDisabled"));
        }

        [Test]
        public async Task CreateCore_WithLogger_LogsErrorWithException_WhenDependencyCheckThrows()
        {
            var expectedException = new ArgumentException("Simulated fatal SDK failure");
            FirebaseAppSdkStandIn.CheckDependenciesHandler = () =>
                Task.FromException<DependencyStatus>(expectedException);
            var logger = new RecordingLogger<FirebaseAppBackend>();

            using var core = FirebaseAppBackend.CreateCore(logger: logger).Build();
            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo(FirebaseInitFailureReason.DependencyCheckFailed));
            Assert.That(logger.Entries.Count, Is.EqualTo(1));
            Assert.That(logger.Entries[0].LogLevel, Is.EqualTo(Microsoft.Extensions.Logging.LogLevel.Error));
            Assert.That(logger.Entries[0].Exception, Is.SameAs(expectedException));
            Assert.That(logger.Entries[0].Message, Does.Contain("DependencyCheckFailed"));
            Assert.That(logger.Entries[0].Message, Does.Contain(result.ErrorMessage!));
        }

        [Test]
        public async Task CreateCore_EndToEndWithFirebaseCoreService_NotifiesListenersAndTracksStats()
        {
            var defaultApp = FirebaseAppSdkStandIn.CreateInstance();
            FirebaseAppSdkStandIn.DefaultInstance = defaultApp;
            var onReadyCalled = false;
            var states = new List<FirebaseInitState>();

            using var core = FirebaseAppBackend.CreateCore().OnStateChanged(state => states.Add(state)).Build();
            using var sub = core.OnReady(() => onReadyCalled = true);

            var result = await core.EnsureInitializedAsync();

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(core.IsReady, Is.True);
            Assert.That(onReadyCalled, Is.True);
            Assert.That(states, Is.EqualTo(new[] { FirebaseInitState.Initializing, FirebaseInitState.Ready }));
            Assert.That(core.GetStats().TotalRuns, Is.EqualTo(1));
            Assert.That(FirebaseAppBackend.Default.AppInstance, Is.SameAs(defaultApp));
        }

        [Test]
        public async Task ResetDefault_HasPlayModeAttributes_AndClearsDefaultAppInstance()
        {
            var method = typeof(FirebaseAppBackend).GetMethod(
                "ResetDefault",
                BindingFlags.NonPublic | BindingFlags.Static
            );
            Assert.That(method, Is.Not.Null);
            Assert.That(method!.GetCustomAttribute<OnEnteringPlayModeAttribute>(), Is.Not.Null);
            Assert.That(method!.GetCustomAttribute<OnExitingPlayModeAttribute>(), Is.Not.Null);

            FirebaseAppSdkStandIn.DefaultInstance = FirebaseAppSdkStandIn.CreateInstance();
            Assert.That(await FirebaseAppBackend.Default.EnsureAppCreatedAsync(), Is.True);
            Assert.That(FirebaseAppBackend.Default.AppInstance, Is.Not.Null);

            method!.Invoke(null, null);

            Assert.That(FirebaseAppBackend.Default.AppInstance, Is.Null);
        }

        private static void InvokeResetDefault()
        {
            var method = typeof(FirebaseAppBackend).GetMethod(
                "ResetDefault",
                BindingFlags.NonPublic | BindingFlags.Static
            );
            method?.Invoke(null, null);
        }

        private sealed class RecordingLogger<T> : ILogger<T>
        {
            private readonly List<LogEntry> _entries = new();

            public IReadOnlyList<LogEntry> Entries => _entries;

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

            public void Log<TState>(
                Microsoft.Extensions.Logging.LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            )
            {
                _entries.Add(new LogEntry(logLevel, exception, formatter(state, exception)));
            }
        }

        private sealed record LogEntry(
            Microsoft.Extensions.Logging.LogLevel LogLevel,
            Exception? Exception,
            string Message
        );
    }
}
