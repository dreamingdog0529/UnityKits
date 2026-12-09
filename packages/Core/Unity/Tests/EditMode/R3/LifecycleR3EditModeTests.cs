using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using R3;

namespace UnityKits.Lifecycle.R3.Tests.EditMode
{
    [TestFixture]
    public sealed class LifecycleR3EditModeTests
    {
        private static readonly bool[] _expectedPauseReplay = { false, true };

        [Test]
        public void ObserveIsPausedAndLowMemory_WorkOnBridgeLifecycle()
        {
            using var lifecycle = new AppLifecycle();
            using var bridge = new UnityAppLifecycleBridge(lifecycle);
            var received = new List<bool>();
            var lowMemoryCount = 0;
            using var pauseSub = lifecycle.ObserveIsPaused().Subscribe(received.Add);
            using var lowMemSub = lifecycle.ObserveLowMemory().Subscribe(_ => lowMemoryCount++);

            lifecycle.SetPaused(true);
            lifecycle.NotifyLowMemory();

            Assert.That(received, Is.EqualTo(_expectedPauseReplay));
            Assert.That(lowMemoryCount, Is.EqualTo(1));
        }

        [Test]
        public void R3Assembly_ExposesOnlyAppLifecycleR3Extensions()
        {
            var exportedTypes = typeof(AppLifecycleR3Extensions)
                .Assembly.GetExportedTypes()
                .Where(t => t.Namespace == "UnityKits.Lifecycle.R3")
                .ToArray();

            Assert.That(exportedTypes, Is.EquivalentTo(new[] { typeof(AppLifecycleR3Extensions) }));
        }
    }
}
