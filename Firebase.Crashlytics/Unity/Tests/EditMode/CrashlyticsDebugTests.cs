#if UNITYKITS_FIREBASECRASHLYTICS_DEBUG
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug;
using UnityKits.Firebase.Crashlytics.Debug;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class CrashlyticsDebugTests
    {
        [Test]
        public void BindDebug_OnReporter_ExposesSnapshotAndControls()
        {
            var hub = new DebugHub();
            var reporter = new BufferedCrashReporter(bufferCapacity: 32);
            reporter.Log("hello");

            using var binding = ((ICrashReporter)reporter).BindDebug(hub);
            var snapshot = hub.CaptureSnapshot();
            var section = snapshot.Sections.Single(s => s.Name == "crashlytics");

            Assert.That(section.Data.HasValue, Is.True);
            Assert.That(section.Data!.Value.GetProperty("bufferedCount").GetInt32(), Is.EqualTo(1));
            Assert.That(section.Data.Value.GetProperty("bufferCapacity").GetInt32(), Is.EqualTo(32));
            Assert.That(snapshot.Controls.Count, Is.EqualTo(3));
        }

        [Test]
        public void BindDebug_OnCoordinator_ExposesStateSnapshot()
        {
            var hub = new DebugHub();
            var coordinator = new CrashlyticsCoordinator(new NullBackend());

            using var binding = coordinator.BindDebug(hub);
            var snapshot = hub.CaptureSnapshot();
            var section = snapshot.Sections.Single(s => s.Name == "crashlytics");

            Assert.That(section.Data.HasValue, Is.True);
            Assert.That(section.Data!.Value.GetProperty("state").GetString(), Is.EqualTo("Uninitialized"));
            Assert.That(section.Data.Value.GetProperty("isInitialized").GetBoolean(), Is.False);
            Assert.That(section.Data.Value.GetProperty("attemptCount").GetInt32(), Is.EqualTo(0));
            Assert.That(snapshot.Controls.Count, Is.EqualTo(4));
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
