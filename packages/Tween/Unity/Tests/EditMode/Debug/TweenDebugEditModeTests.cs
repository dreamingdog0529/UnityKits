#if UNITYKITS_TWEEN_DEBUG
using NUnit.Framework;
using UnityKits.Debug;
using UnityKits.Tween.Debug;

namespace UnityKits.Tween.Unity.Tests.EditMode
{
    [TestFixture]
    public sealed class TweenDebugEditModeTests
    {
        [Test]
        public void DebugAdapter_ReportsSnapshotAndCancelsAll()
        {
            using var runner = new TweenRunner();
            var hub = new DebugHub();
            using var binding = runner.BindDebug(hub);

            runner.To(0f, 1f, 1f, _ => { });
            var section = hub.CaptureSection("tween");
            Assert.That(section, Is.Not.Null);
            Assert.That(section!.Data.HasValue, Is.True);
            Assert.That(section.Data!.Value.GetProperty("activeCount").GetInt32(), Is.EqualTo(1));

            hub.Invoke("tween.cancelAll");
            Assert.That(runner.ActiveCount, Is.EqualTo(0));
        }
    }
}
#endif
