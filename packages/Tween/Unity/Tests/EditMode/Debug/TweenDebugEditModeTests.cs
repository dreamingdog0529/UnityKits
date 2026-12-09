#if UNITYKITS_TWEEN_DEBUG
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Signals;
using UnityKits.Tween.Debug;

namespace UnityKits.Tween.Unity.Tests.EditMode
{
    [TestFixture]
    public sealed class TweenDebugEditModeTests
    {
        [Test]
        public async Task DebugAdapter_ReportsSnapshotAndCancelsAll()
        {
            using var runner = new TweenRunner();
            using var hub = SignalHost.Create().Build();
            using var binding = runner.BindDebug(hub);

            runner.To(0f, 1f, 1f, _ => { });
            hub.TryGetSection("tween", out var section);
            Assert.That(section, Is.Not.Null);
            Assert.That(section!.Data.HasValue, Is.True);
            Assert.That(section.Data!.Value.GetProperty("activeCount").GetInt32(), Is.EqualTo(1));

            await hub.InvokeAsync("tween.cancelAll");
            Assert.That(runner.ActiveCount, Is.EqualTo(0));
        }
    }
}
#endif
