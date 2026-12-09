#if UNITYKITS_FIREBASECRASHLYTICS_DEBUG
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Signals;
using UnityKits.Firebase.Crashlytics.Debug;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class CrashlyticsDebugTests
    {
        [Test]
        public async Task BindDebug_OnReporter_ExposesSnapshotControlsAndUnregistersOnDispose()
        {
            using var hub = SignalHost.Create().Build();
            var reporter = new BufferedCrashReporter(bufferCapacity: 32);
            reporter.Log("hello");

            var binding = ((ICrashReporter)reporter).BindDebug(hub);
            var snapshot = hub.CaptureSnapshot();
            var section = snapshot.Sections.Single(s => s.Name == "crashlytics");

            Assert.That(section.Data.HasValue, Is.True);
            Assert.That(section.Data!.Value.GetProperty("bufferedCount").GetInt32(), Is.EqualTo(1));
            Assert.That(section.Data.Value.GetProperty("bufferCapacity").GetInt32(), Is.EqualTo(32));
            Assert.That(snapshot.Nodes.Count, Is.EqualTo(3));

            await hub.SetValueAsync("crashlytics.collectionEnabled", false);
            await hub.SetValueAsync("crashlytics.reportUncaughtAsFatal", true);
            await hub.InvokeAsync("crashlytics.testLog");

            Assert.That(reporter.CollectionEnabled, Is.False);
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.True);
            Assert.That(reporter.BufferedCount, Is.EqualTo(2));

            binding.Dispose();
            var afterDispose = hub.CaptureSnapshot();
            Assert.That(afterDispose.Sections, Is.Empty);
            Assert.That(afterDispose.Nodes, Is.Empty);
        }

        [Test]
        public void BindDebug_OnNonBufferedReporter_ExposesMinimalSnapshot()
        {
            using var hub = SignalHost.Create().Build();
            using var binding = NullCrashReporter.Instance.BindDebug(hub);
            var snapshot = hub.CaptureSnapshot();
            var section = snapshot.Sections.Single(s => s.Name == "crashlytics");

            Assert.That(section.Data.HasValue, Is.True);
            Assert.That(
                section.Data!.Value.GetProperty("reporterType").GetString(),
                Is.EqualTo(nameof(NullCrashReporter))
            );
            Assert.That(section.Data.Value.TryGetProperty("bufferedCount", out _), Is.False);
        }

        [Test]
        public async Task BindDebug_OnCoordinator_ExposesStateSnapshotAndRetryInteractability()
        {
            using var hub = SignalHost.Create().Build();
            using var coordinator = new CrashlyticsCoordinator(new NullBackend());

            using var binding = coordinator.BindDebug(hub);
            var initialSnapshot = hub.CaptureSnapshot();
            var section = initialSnapshot.Sections.Single(s => s.Name == "crashlytics");
            var retryBeforeFail = initialSnapshot.Nodes.Single(c => c.Id == "crashlytics.retryInit");

            Assert.That(section.Data.HasValue, Is.True);
            Assert.That(section.Data!.Value.GetProperty("state").GetString(), Is.EqualTo("Uninitialized"));
            Assert.That(section.Data.Value.GetProperty("isInitialized").GetBoolean(), Is.False);
            Assert.That(section.Data.Value.GetProperty("attemptCount").GetInt32(), Is.EqualTo(0));
            Assert.That(initialSnapshot.Nodes.Count, Is.EqualTo(4));
            Assert.That(retryBeforeFail.IsEnabled, Is.False);

            await coordinator.InitializeAsync();

            var failedSnapshot = hub.CaptureSnapshot();
            var retryAfterFail = failedSnapshot.Nodes.Single(c => c.Id == "crashlytics.retryInit");
            Assert.That(retryAfterFail.IsEnabled, Is.True);
        }

        [Test]
        public void BindDebug_InvalidArguments_Throw()
        {
            using var hub = SignalHost.Create().Build();
            var reporter = NullCrashReporter.Instance;
            using var coordinator = new CrashlyticsCoordinator(new NullBackend());

            Assert.Throws<ArgumentNullException>(() => ((ICrashReporter)null!).BindDebug(hub));
            Assert.Throws<ArgumentNullException>(() => reporter.BindDebug(null!));
            Assert.Throws<ArgumentException>(() => reporter.BindDebug(hub, sectionName: " "));
            Assert.Throws<ArgumentException>(() => reporter.BindDebug(hub, controlPrefix: ""));

            Assert.Throws<ArgumentNullException>(() => ((CrashlyticsCoordinator)null!).BindDebug(hub));
            Assert.Throws<ArgumentNullException>(() => coordinator.BindDebug(null!));
            Assert.Throws<ArgumentException>(() => coordinator.BindDebug(hub, sectionName: ""));
            Assert.Throws<ArgumentException>(() => coordinator.BindDebug(hub, controlPrefix: "  "));
        }

        private sealed class NullBackend : ICrashlyticsBackend
        {
            public ValueTask<ICrashReporter?> InitializeAsync(CancellationToken cancellationToken = default)
            {
                return new ValueTask<ICrashReporter?>((ICrashReporter?)null);
            }
        }
    }
}
#endif
