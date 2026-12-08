using System.Text.Json;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityKits.Debug;
using UnityKits.Input.Tests;

namespace UnityKits.Input.Debug.Tests
{
    public sealed class InputDebugExtensionsTests
    {
        [Test]
        public void BindDebug_CapturesSnapshotAndControlsSuppressAndReset()
        {
            var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("Player").Build();
            master.Player.Jump.ApplyBindingOverride(0, "<Keyboard>/j");

            var hub = new DebugHub();
            using (service.BindDebug(hub))
            {
                var section = hub.CaptureSection("input");
                Assert.That(section, Is.Not.Null);
                var inputSection = section!.Data!.Value;
                Assert.That(inputSection.GetProperty("isSuppressed").GetBoolean(), Is.False);
                Assert.That(inputSection.GetProperty("isRebinding").GetBoolean(), Is.False);
                Assert.That(inputSection.GetProperty("overrideCount").GetInt32(), Is.EqualTo(1));
                Assert.That(inputSection.GetProperty("activeMaps")[0].GetString(), Is.EqualTo("Player"));

                var toggleResult = hub.SetValue("input.suppressed", JsonSerializer.SerializeToElement(true));
                Assert.That(toggleResult.IsSuccess, Is.True);
                Assert.That(service.IsSuppressed, Is.True);

                var resetResult = hub.Invoke("input.resetBindings");
                Assert.That(resetResult.IsSuccess, Is.True);

                var afterReset = hub.CaptureSection("input")!.Data!.Value;
                Assert.That(afterReset.GetProperty("overrideCount").GetInt32(), Is.EqualTo(0));

                var unSuppressResult = hub.SetValue("input.suppressed", JsonSerializer.SerializeToElement(false));
                Assert.That(unSuppressResult.IsSuccess, Is.True);
                Assert.That(service.IsSuppressed, Is.False);
            }

            // Debug 登録を Dispose するとデバッグ由来の抑止も解除される
            Assert.That(service.IsSuppressed, Is.False);
        }

        [Test]
        public void BindDebug_AfterServiceDispose_ReportsDisposedAndDoesNotThrowOnCommands()
        {
            var master = new TestInputMaster();
            var service = InputService.FromAsset(master.Asset).WithInitialMap("Player").Build();
            var hub = new DebugHub();
            using var debugBinding = service.BindDebug(hub);

            service.Dispose();

            var section = hub.CaptureSection("input")!.Data!.Value;
            Assert.That(section.GetProperty("disposed").GetBoolean(), Is.True);
            Assert.DoesNotThrow(() => hub.SetValue("input.suppressed", JsonSerializer.SerializeToElement(true)));
            Assert.DoesNotThrow(() => hub.Invoke("input.resetBindings"));
        }
    }
}
