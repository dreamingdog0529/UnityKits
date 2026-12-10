using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Firebase.Core;
using UnityKits.Firebase.Crashlytics.Firebase;
using UnityKits.Firebase.Crashlytics.Tests.StandIns;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    [TestFixture]
    [NonParallelizable]
    public sealed class FirebaseCrashlyticsAdapterTests
    {
        private static readonly bool[] _expectedFalse = [false];
        private static readonly bool[] _expectedFalseTrue = [false, true];
        private static readonly bool[] _expectedTrue = [true];
        private static readonly bool[] _expectedTrueFalse = [true, false];
        private static readonly string[] _expectedCheckpoint1 = ["checkpoint-1"];
        private static readonly string[] _expectedBootStart = ["boot-start"];
        private static readonly string[] _expectedBootAndPost = ["boot-start", "post-init"];

        [SetUp]
        public void SetUp()
        {
            FirebaseCrashlyticsSdkStandIn.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            FirebaseCrashlyticsSdkStandIn.Reset();
        }

        [Test]
        public void Reporter_CollectionEnabled_ReadsWritesAndRaisesEventOnlyOnChange()
        {
            var reporter = new FirebaseCrashlyticsReporter();
            var observed = new List<bool>();
            reporter.CollectionEnabledChanged += value => observed.Add(value);

            Assert.That(reporter.CollectionEnabled, Is.True);

            reporter.CollectionEnabled = true;
            Assert.That(observed, Is.Empty);

            reporter.CollectionEnabled = false;
            Assert.That(reporter.CollectionEnabled, Is.False);
            Assert.That(FirebaseCrashlyticsSdkStandIn.CollectionEnabled, Is.False);
            Assert.That(observed, Is.EqualTo(_expectedFalse));

            reporter.CollectionEnabled = false;
            Assert.That(observed, Is.EqualTo(_expectedFalse));

            reporter.CollectionEnabled = true;
            Assert.That(reporter.CollectionEnabled, Is.True);
            Assert.That(FirebaseCrashlyticsSdkStandIn.CollectionEnabled, Is.True);
            Assert.That(observed, Is.EqualTo(_expectedFalseTrue));
        }

        [Test]
        public void Reporter_ReportUncaughtExceptionsAsFatal_ReadsWritesAndRaisesEventOnlyOnChange()
        {
            var reporter = new FirebaseCrashlyticsReporter();
            var observed = new List<bool>();
            reporter.ReportUncaughtExceptionsAsFatalChanged += value => observed.Add(value);

            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.False);

            reporter.ReportUncaughtExceptionsAsFatal = false;
            Assert.That(observed, Is.Empty);

            reporter.ReportUncaughtExceptionsAsFatal = true;
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.True);
            Assert.That(FirebaseCrashlyticsSdkStandIn.ReportUncaughtExceptionsAsFatal, Is.True);
            Assert.That(observed, Is.EqualTo(_expectedTrue));

            reporter.ReportUncaughtExceptionsAsFatal = true;
            Assert.That(observed, Is.EqualTo(_expectedTrue));

            reporter.ReportUncaughtExceptionsAsFatal = false;
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.False);
            Assert.That(FirebaseCrashlyticsSdkStandIn.ReportUncaughtExceptionsAsFatal, Is.False);
            Assert.That(observed, Is.EqualTo(_expectedTrueFalse));
        }

        [Test]
        public void Reporter_CollectionEnabled_WhenSdkThrows_FallsBackToCacheAndAbsorbsException()
        {
            var reporter = new FirebaseCrashlyticsReporter();
            var observed = new List<bool>();
            reporter.CollectionEnabledChanged += value => observed.Add(value);

            FirebaseCrashlyticsSdkStandIn.ThrowOnGetCollectionEnabled = new InvalidOperationException("get boom");
            FirebaseCrashlyticsSdkStandIn.ThrowOnSetCollectionEnabled = new InvalidOperationException("set boom");

            Assert.That(reporter.CollectionEnabled, Is.True);

            Assert.DoesNotThrow(() => reporter.CollectionEnabled = false);
            Assert.That(reporter.CollectionEnabled, Is.False);
            Assert.That(observed, Is.EqualTo(_expectedFalse));

            Assert.DoesNotThrow(() => reporter.CollectionEnabled = false);
            Assert.That(observed, Is.EqualTo(_expectedFalse));

            Assert.DoesNotThrow(() => reporter.CollectionEnabled = true);
            Assert.That(reporter.CollectionEnabled, Is.True);
            Assert.That(observed, Is.EqualTo(_expectedFalseTrue));
        }

        [Test]
        public void Reporter_CollectionEnabled_WhenOnlySdkSetterThrows_FallsBackToCacheAndAbsorbsException()
        {
            var reporter = new FirebaseCrashlyticsReporter();
            var observed = new List<bool>();
            reporter.CollectionEnabledChanged += value => observed.Add(value);

            FirebaseCrashlyticsSdkStandIn.ThrowOnSetCollectionEnabled = new InvalidOperationException("set boom");

            Assert.DoesNotThrow(() => reporter.CollectionEnabled = false);
            Assert.That(global::Firebase.Crashlytics.Crashlytics.IsCrashlyticsCollectionEnabled, Is.True);
            Assert.That(observed, Is.EqualTo(_expectedFalse));
        }

        [Test]
        public void Reporter_ReportUncaughtExceptionsAsFatal_WhenSdkThrows_FallsBackToCacheAndAbsorbsException()
        {
            var reporter = new FirebaseCrashlyticsReporter();
            var observed = new List<bool>();
            reporter.ReportUncaughtExceptionsAsFatalChanged += value => observed.Add(value);

            FirebaseCrashlyticsSdkStandIn.ThrowOnGetReportUncaughtExceptionsAsFatal = new InvalidOperationException(
                "get boom"
            );
            FirebaseCrashlyticsSdkStandIn.ThrowOnSetReportUncaughtExceptionsAsFatal = new InvalidOperationException(
                "set boom"
            );

            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.False);

            Assert.DoesNotThrow(() => reporter.ReportUncaughtExceptionsAsFatal = true);
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.True);
            Assert.That(observed, Is.EqualTo(_expectedTrue));

            Assert.DoesNotThrow(() => reporter.ReportUncaughtExceptionsAsFatal = true);
            Assert.That(observed, Is.EqualTo(_expectedTrue));

            Assert.DoesNotThrow(() => reporter.ReportUncaughtExceptionsAsFatal = false);
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.False);
            Assert.That(observed, Is.EqualTo(_expectedTrueFalse));
        }

        [Test]
        public void Reporter_ReportUncaughtExceptionsAsFatal_WhenOnlySdkSetterThrows_FallsBackToCacheAndAbsorbsException()
        {
            var reporter = new FirebaseCrashlyticsReporter();
            var observed = new List<bool>();
            reporter.ReportUncaughtExceptionsAsFatalChanged += value => observed.Add(value);

            FirebaseCrashlyticsSdkStandIn.ThrowOnSetReportUncaughtExceptionsAsFatal = new InvalidOperationException(
                "set boom"
            );

            Assert.DoesNotThrow(() => reporter.ReportUncaughtExceptionsAsFatal = true);
            Assert.That(global::Firebase.Crashlytics.Crashlytics.ReportUncaughtExceptionsAsFatal, Is.False);
            Assert.That(observed, Is.EqualTo(_expectedTrue));
        }

        [Test]
        public void Reporter_Log_ValidatesNull_ForwardsToSdk_AndAbsorbsSdkException()
        {
            var reporter = new FirebaseCrashlyticsReporter();

            Assert.Throws<ArgumentNullException>(() => reporter.Log(null!));

            reporter.Log("checkpoint-1");
            Assert.That(FirebaseCrashlyticsSdkStandIn.Logs, Is.EqualTo(_expectedCheckpoint1));

            FirebaseCrashlyticsSdkStandIn.ThrowOnLog = new InvalidOperationException("log boom");
            Assert.DoesNotThrow(() => reporter.Log("checkpoint-2"));
            Assert.That(FirebaseCrashlyticsSdkStandIn.Logs, Is.EqualTo(_expectedCheckpoint1));
        }

        [Test]
        public void Reporter_RecordException_ValidatesNull_ForwardsToSdk_AndAbsorbsSdkException()
        {
            var reporter = new FirebaseCrashlyticsReporter();
            var first = new InvalidOperationException("first");
            var second = new ArgumentException("second");

            Assert.Throws<ArgumentNullException>(() => reporter.RecordException(null!));

            reporter.RecordException(first);
            Assert.That(FirebaseCrashlyticsSdkStandIn.Exceptions, Is.EqualTo(new Exception[] { first }));

            FirebaseCrashlyticsSdkStandIn.ThrowOnLogException = new InvalidOperationException("ex boom");
            Assert.DoesNotThrow(() => reporter.RecordException(second));
            Assert.That(FirebaseCrashlyticsSdkStandIn.Exceptions, Is.EqualTo(new Exception[] { first }));
        }

        [Test]
        public void Reporter_SetCustomKey_ValidatesNull_ForwardsToSdk_AndAbsorbsSdkException()
        {
            var reporter = new FirebaseCrashlyticsReporter();

            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey(null!, "value"));
            Assert.Throws<ArgumentNullException>(() => reporter.SetCustomKey("key", null!));

            reporter.SetCustomKey("env", "staging");
            Assert.That(FirebaseCrashlyticsSdkStandIn.CustomKeys, Is.EqualTo(new[] { ("env", "staging") }));

            FirebaseCrashlyticsSdkStandIn.ThrowOnSetCustomKey = new InvalidOperationException("key boom");
            Assert.DoesNotThrow(() => reporter.SetCustomKey("env", "prod"));
            Assert.That(FirebaseCrashlyticsSdkStandIn.CustomKeys, Is.EqualTo(new[] { ("env", "staging") }));
        }

        [Test]
        public void Reporter_SetUserId_NormalizesNullToEmptyString_AndAbsorbsSdkException()
        {
            var reporter = new FirebaseCrashlyticsReporter();

            reporter.SetUserId("user-42");
            reporter.SetUserId(null);

            Assert.That(FirebaseCrashlyticsSdkStandIn.UserIds, Is.EqualTo(new[] { "user-42", string.Empty }));
            Assert.That(FirebaseCrashlyticsSdkStandIn.UserId, Is.EqualTo(string.Empty));

            FirebaseCrashlyticsSdkStandIn.ThrowOnSetUserId = new InvalidOperationException("uid boom");
            Assert.DoesNotThrow(() => reporter.SetUserId("user-99"));
            Assert.That(FirebaseCrashlyticsSdkStandIn.UserIds, Is.EqualTo(new[] { "user-42", string.Empty }));
        }

        [Test]
        public void Reporter_EventHandlers_IsolateExceptionsBetweenSubscribers()
        {
            var reporter = new FirebaseCrashlyticsReporter();
            var collectionSecondCalled = false;
            var fatalSecondCalled = false;

            reporter.CollectionEnabledChanged += _ => throw new InvalidOperationException("handler 1 boom");
            reporter.CollectionEnabledChanged += value => collectionSecondCalled = !value;

            reporter.ReportUncaughtExceptionsAsFatalChanged += _ =>
                throw new InvalidOperationException("handler 1 boom");
            reporter.ReportUncaughtExceptionsAsFatalChanged += value => fatalSecondCalled = value;

            Assert.DoesNotThrow(() => reporter.CollectionEnabled = false);
            Assert.DoesNotThrow(() => reporter.ReportUncaughtExceptionsAsFatal = true);

            Assert.That(collectionSecondCalled, Is.True);
            Assert.That(fatalSecondCalled, Is.True);
        }

        [Test]
        public void Backend_Constructor_NullFirebaseCore_ThrowsArgumentNullException()
        {
            var ex = Assert.Throws<ArgumentNullException>(() => new FirebaseCrashlyticsBackend(null!));
            Assert.That(ex!.ParamName, Is.EqualTo("firebaseCore"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task Backend_InitializeAsync_WhenCoreReady_ReturnsReporterAndAppliesFatalFlag(
            bool reportUncaughtExceptionsAsFatal
        )
        {
            FirebaseCrashlyticsSdkStandIn.ReportUncaughtExceptionsAsFatal = !reportUncaughtExceptionsAsFatal;
            using var core = FirebaseCore
                .Create(new StubFirebaseBackend(FirebaseDependencyStatus.Available, true))
                .Build();
            var backend = new FirebaseCrashlyticsBackend(core, reportUncaughtExceptionsAsFatal);

            var reporter = await backend.InitializeAsync();

            Assert.That(reporter, Is.TypeOf<FirebaseCrashlyticsReporter>());
            Assert.That(reporter!.ReportUncaughtExceptionsAsFatal, Is.EqualTo(reportUncaughtExceptionsAsFatal));
            Assert.That(
                FirebaseCrashlyticsSdkStandIn.ReportUncaughtExceptionsAsFatal,
                Is.EqualTo(reportUncaughtExceptionsAsFatal)
            );
        }

        [Test]
        public async Task Backend_InitializeAsync_WhenCoreDisabled_ReturnsNull()
        {
            var backend = new FirebaseCrashlyticsBackend(FirebaseCore.Disabled);

            var reporter = await backend.InitializeAsync();

            Assert.That(reporter, Is.Null);
            Assert.That(FirebaseCrashlyticsSdkStandIn.CallOrder, Is.Empty);
        }

        [Test]
        public async Task Backend_InitializeAsync_WhenCoreFailsInitialization_ReturnsNull()
        {
            using var core = FirebaseCore
                .Create(new StubFirebaseBackend(FirebaseDependencyStatus.UnavailableDisabled, false))
                .Build();
            var backend = new FirebaseCrashlyticsBackend(core);

            var reporter = await backend.InitializeAsync();

            Assert.That(reporter, Is.Null);
            Assert.That(FirebaseCrashlyticsSdkStandIn.CallOrder, Is.Empty);
        }

        [Test]
        public void FirebaseCrashlytics_CreateBuilderAndCoordinator_NullCore_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => FirebaseCrashlytics.CreateBuilder(null!));
            Assert.Throws<ArgumentNullException>(() => FirebaseCrashlytics.CreateCoordinator(null!));
        }

        [Test]
        public async Task FirebaseCrashlytics_EndToEnd_InitializesAndFlushesPreInitBufferToStandInSdk()
        {
            var coreGate = new TaskCompletionSource<FirebaseDependencyStatus>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            using var core = FirebaseCore
                .Create(new StubFirebaseBackend(() => new ValueTask<FirebaseDependencyStatus>(coreGate.Task), true))
                .Build();
            using var coordinator = FirebaseCrashlytics.CreateCoordinator(
                core,
                bufferCapacity: 16,
                reportUncaughtExceptionsAsFatal: true
            );

            var bufferedEx = new InvalidOperationException("buffered failure");
            coordinator.Reporter.Log("boot-start");
            coordinator.Reporter.SetCustomKey("scene", "title");
            coordinator.Reporter.SetUserId("player-7");
            coordinator.Reporter.RecordException(bufferedEx);

            Assert.That(coordinator.IsInitialized, Is.False);
            Assert.That(FirebaseCrashlyticsSdkStandIn.CallOrder, Is.Empty);

            var initTask = coordinator.InitializeAsync().AsTask();
            coreGate.SetResult(FirebaseDependencyStatus.Available);
            var initialized = await initTask.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.That(initialized, Is.True);
            Assert.That(coordinator.IsInitialized, Is.True);
            Assert.That(coordinator.State, Is.EqualTo(CrashlyticsInitializationState.Succeeded));
            Assert.That(FirebaseCrashlyticsSdkStandIn.ReportUncaughtExceptionsAsFatal, Is.True);
            Assert.That(FirebaseCrashlyticsSdkStandIn.Logs, Is.EqualTo(_expectedBootStart));
            Assert.That(FirebaseCrashlyticsSdkStandIn.CustomKeys, Is.EqualTo(new[] { ("scene", "title") }));
            Assert.That(FirebaseCrashlyticsSdkStandIn.UserId, Is.EqualTo("player-7"));
            Assert.That(FirebaseCrashlyticsSdkStandIn.Exceptions, Is.EqualTo(new Exception[] { bufferedEx }));

            coordinator.Reporter.Log("post-init");
            Assert.That(FirebaseCrashlyticsSdkStandIn.Logs, Is.EqualTo(_expectedBootAndPost));
        }

        [Test]
        public async Task FirebaseCrashlytics_EndToEnd_WhenFirebaseCoreDisabled_DoesNotFlushToSdk()
        {
            using var coordinator = FirebaseCrashlytics.CreateBuilder(FirebaseCore.Disabled).Build();
            coordinator.Reporter.Log("buffered-before-disabled");

            var initialized = await coordinator.InitializeAsync();

            Assert.That(initialized, Is.False);
            Assert.That(coordinator.State, Is.EqualTo(CrashlyticsInitializationState.Failed));
            Assert.That(FirebaseCrashlyticsSdkStandIn.CallOrder, Is.Empty);
        }

        private sealed class StubFirebaseBackend : IFirebaseBackend
        {
            private readonly Func<ValueTask<FirebaseDependencyStatus>> _checkDependencies;
            private readonly bool _appCreated;

            public StubFirebaseBackend(FirebaseDependencyStatus status, bool appCreated)
                : this(() => new ValueTask<FirebaseDependencyStatus>(status), appCreated) { }

            public StubFirebaseBackend(Func<ValueTask<FirebaseDependencyStatus>> checkDependencies, bool appCreated)
            {
                _checkDependencies = checkDependencies;
                _appCreated = appCreated;
            }

            public ValueTask<FirebaseDependencyStatus> CheckAndFixDependenciesAsync(
                CancellationToken cancellationToken = default
            ) => _checkDependencies();

            public ValueTask<bool> EnsureAppCreatedAsync(CancellationToken cancellationToken = default) =>
                new(_appCreated);
        }
    }
}
