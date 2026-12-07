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
        private static readonly bool[] _expectedInitializedFlags = { false, false, true };
        private static readonly bool[] _expectedCollectionValues = { true, false };
        private static readonly bool[] _expectedFatalValues = { true };

        [Test]
        public async Task ObserveStateAndIsInitialized_EmitInitialAndTransitions()
        {
            var backend = new ImmediateBackend(NullCrashReporter.Instance);
            var coordinator = new CrashlyticsCoordinator(backend);
            var states = new List<CrashlyticsInitializationState>();
            var initializedFlags = new List<bool>();

            using var s1 = coordinator.ObserveState().Subscribe(states.Add);
            using var s2 = coordinator.ObserveIsInitialized().Subscribe(initializedFlags.Add);

            await coordinator.InitializeAsync();

            Assert.That(states, Is.EqualTo(_expectedStates));
            Assert.That(initializedFlags, Is.EqualTo(_expectedInitializedFlags));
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
