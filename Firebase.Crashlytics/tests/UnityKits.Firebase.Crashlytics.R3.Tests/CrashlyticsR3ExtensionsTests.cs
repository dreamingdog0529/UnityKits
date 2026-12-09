using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;

namespace UnityKits.Firebase.Crashlytics.R3.Tests
{
    public sealed class CrashlyticsR3ExtensionsTests
    {
        private static readonly CrashlyticsInitializationState[] _expectedStates =
        {
            CrashlyticsInitializationState.Uninitialized,
            CrashlyticsInitializationState.Initializing,
            CrashlyticsInitializationState.Succeeded,
        };
        private static readonly CrashlyticsInitializationState[] _expectedStatesNoReplay =
        {
            CrashlyticsInitializationState.Initializing,
            CrashlyticsInitializationState.Succeeded,
        };
        private static readonly bool[] _expectedInitializedFlags = { false, false, true };
        private static readonly bool[] _expectedInitializedFlagsNoReplay = { false, true };
        private static readonly bool[] _expectedCollectionValues = { true, false };
        private static readonly bool[] _expectedFatalValues = { true };

        [Test]
        public void NullArguments_ThrowArgumentNullException()
        {
            CrashlyticsCoordinator coordinator = null!;
            ICrashReporter reporter = null!;

            Assert.Throws<ArgumentNullException>(() => coordinator.ObserveState());
            Assert.Throws<ArgumentNullException>(() => coordinator.ObserveIsInitialized());
            Assert.Throws<ArgumentNullException>(() => reporter.ObserveCollectionEnabled());
            Assert.Throws<ArgumentNullException>(() => reporter.ObserveReportUncaughtExceptionsAsFatal());
        }

        [Test]
        public async Task ObserveStateAndIsInitialized_EmitInitialAndTransitions()
        {
            var backend = new ImmediateBackend(NullCrashReporter.Instance);
            using var coordinator = new CrashlyticsCoordinator(backend);
            var states = new List<CrashlyticsInitializationState>();
            var initializedFlags = new List<bool>();

            using var s1 = coordinator.ObserveState().Subscribe(states.Add);
            using var s2 = coordinator.ObserveIsInitialized().Subscribe(initializedFlags.Add);

            await coordinator.InitializeAsync();

            Assert.That(states, Is.EqualTo(_expectedStates));
            Assert.That(initializedFlags, Is.EqualTo(_expectedInitializedFlags));
        }

        [Test]
        public async Task ObserveStateAndIsInitialized_WithoutReplay_SkipsInitialAndStopsAfterDispose()
        {
            var backend = new ImmediateBackend(NullCrashReporter.Instance);
            using var coordinator = new CrashlyticsCoordinator(backend);
            var states = new List<CrashlyticsInitializationState>();
            var initializedFlags = new List<bool>();

            var s1 = coordinator.ObserveState(replayCurrent: false).Subscribe(states.Add);
            var s2 = coordinator.ObserveIsInitialized(replayCurrent: false).Subscribe(initializedFlags.Add);

            await coordinator.InitializeAsync();
            s1.Dispose();
            s2.Dispose();

            Assert.That(states, Is.EqualTo(_expectedStatesNoReplay));
            Assert.That(initializedFlags, Is.EqualTo(_expectedInitializedFlagsNoReplay));
        }

        [Test]
        public void ObserveReporterFlags_RespectReplayCurrentAndDispose()
        {
            var reporter = new BufferedCrashReporter();
            var collectionValues = new List<bool>();
            var fatalValues = new List<bool>();

            var d1 = reporter.ObserveCollectionEnabled(replayCurrent: true).Subscribe(collectionValues.Add);
            var d2 = reporter.ObserveReportUncaughtExceptionsAsFatal(replayCurrent: false).Subscribe(fatalValues.Add);

            reporter.CollectionEnabled = false;
            reporter.ReportUncaughtExceptionsAsFatal = true;

            d1.Dispose();
            d2.Dispose();

            reporter.CollectionEnabled = true;
            reporter.ReportUncaughtExceptionsAsFatal = false;

            Assert.That(collectionValues, Is.EqualTo(_expectedCollectionValues));
            Assert.That(fatalValues, Is.EqualTo(_expectedFatalValues));
        }

        [Test]
        public void Subscribe_WhenGetterThrowsDuringReplay_UnsubscribesHandler()
        {
            var reporter = new ThrowingGetterReporter();
            var received = new List<bool>();

            Assert.Throws<InvalidOperationException>(() =>
                reporter.ObserveCollectionEnabled(replayCurrent: true).Subscribe(received.Add)
            );

            reporter.RaiseCollectionEnabledChanged(false);

            Assert.That(reporter.SubscriberCount, Is.EqualTo(0));
            Assert.That(received, Is.Empty);
        }

        private sealed class ThrowingGetterReporter : ICrashReporter
        {
            private Action<bool>? _collectionChanged;

            public int SubscriberCount => _collectionChanged?.GetInvocationList().Length ?? 0;

            public bool CollectionEnabled
            {
                get => throw new InvalidOperationException("getter boom");
                set { }
            }

            public bool ReportUncaughtExceptionsAsFatal { get; set; }

            public event Action<bool>? CollectionEnabledChanged
            {
                add => _collectionChanged += value;
                remove => _collectionChanged -= value;
            }

            public event Action<bool>? ReportUncaughtExceptionsAsFatalChanged
            {
                add { }
                remove { }
            }

            public void RaiseCollectionEnabledChanged(bool value) => _collectionChanged?.Invoke(value);

            public void Log(string message) { }

            public void RecordException(Exception exception) { }

            public void SetCustomKey(string key, string value) { }

            public void SetUserId(string? userId) { }
        }

        private sealed class ImmediateBackend : ICrashlyticsBackend
        {
            private readonly ICrashReporter? _reporter;

            public ImmediateBackend(ICrashReporter? reporter)
            {
                _reporter = reporter;
            }

            public ValueTask<ICrashReporter?> InitializeAsync(CancellationToken cancellationToken = default)
            {
                return new ValueTask<ICrashReporter?>(_reporter);
            }
        }
    }
}
