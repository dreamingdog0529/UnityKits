using System;
using System.Text.Json;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityKits.Debug.Signals;
using UnityKits.Input.Tests;

namespace UnityKits.Input.Debug.Tests
{
    public sealed class InputDebugExtensionsTests
    {
        [Test]
        public void BindDebug_CapturesSnapshotAndControlsSuppressAndReset()
        {
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("Player").Build();
            master.Player.Jump.ApplyBindingOverride(0, "<Keyboard>/j");

            using var hub = SignalHost.Create().Build();
            using (service.BindDebug(hub))
            {
                hub.TryGetSection("input", out var section);
                Assert.That(section, Is.Not.Null);
                var inputSection = section!.Data!.Value;
                Assert.That(inputSection.GetProperty("disposed").GetBoolean(), Is.False);
                Assert.That(inputSection.GetProperty("isSuppressed").GetBoolean(), Is.False);
                Assert.That(inputSection.GetProperty("isRebinding").GetBoolean(), Is.False);
                Assert.That(inputSection.GetProperty("overrideCount").GetInt32(), Is.EqualTo(1));
                Assert.That(inputSection.GetProperty("activeMaps")[0].GetString(), Is.EqualTo("Player"));

                var toggleResult = hub.SetValue("input.suppressed", true);
                Assert.That(toggleResult.IsSuccess, Is.True);
                Assert.That(service.IsSuppressed, Is.True);

                var resetResult = hub.Invoke("input.resetBindings");
                Assert.That(resetResult.IsSuccess, Is.True);

                Assert.That(hub.TryGetSection("input", out var afterResetSec), Is.True);
                var afterReset = afterResetSec!.Data!.Value;
                Assert.That(afterReset.GetProperty("overrideCount").GetInt32(), Is.EqualTo(0));

                var unSuppressResult = hub.SetValue("input.suppressed", false);
                Assert.That(unSuppressResult.IsSuccess, Is.True);
                Assert.That(service.IsSuppressed, Is.False);
            }
        }

        [Test]
        public void BindDebug_DisposeWhileSuppressed_ReleasesDebugSuppress()
        {
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("Player").Build();
            using var hub = SignalHost.Create().Build();
            var debugBinding = service.BindDebug(hub);

            var toggleResult = hub.SetValue("input.suppressed", true);
            Assert.That(toggleResult.IsSuccess, Is.True);
            Assert.That(service.IsSuppressed, Is.True);

            debugBinding.Dispose();

            Assert.That(service.IsSuppressed, Is.False);
        }

        [Test]
        public void BindDebug_ExternalSuppress_IsIsolatedFromDebugToggleAndPreservedAfterDispose()
        {
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("Player").Build();
            using var hub = SignalHost.Create().Build();

            using var outer = service.Suppress();
            using (service.BindDebug(hub))
            {
                Assert.That(hub.TryGetNode("input.suppressed", out var toggleNode), Is.True);
                Assert.That(toggleNode!.Kind, Is.EqualTo(SignalNodeKind.Toggle));
                Assert.That(toggleNode.Value.TryGetBool(out var initialSuppressed) && !initialSuppressed, Is.True);
                Assert.That(service.IsSuppressed, Is.True);

                var enableResult = hub.SetValue("input.suppressed", true);
                Assert.That(enableResult.IsSuccess, Is.True);
                Assert.That(
                    hub.TryGetNode("input.suppressed", out toggleNode)
                        && toggleNode!.Value.TryGetBool(out var nowSuppressed)
                        && nowSuppressed,
                    Is.True
                );
            }

            Assert.That(service.IsSuppressed, Is.True);

            outer.Dispose();
            Assert.That(service.IsSuppressed, Is.False);
        }

        [Test]
        public void BindDebug_AfterServiceDispose_ReportsDisposedAndDoesNotThrowOnCommands()
        {
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("Player").Build();
            using var hub = SignalHost.Create().Build();
            using var debugBinding = service.BindDebug(hub);

            Assert.That(hub.SetValue("input.suppressed", true).IsSuccess, Is.True);

            service.Dispose();

            Assert.That(hub.TryGetSection("input", out var sectionSec), Is.True);
            var section = sectionSec!.Data!.Value;
            Assert.That(section.GetProperty("disposed").GetBoolean(), Is.True);
            Assert.That(section.GetProperty("activeMaps").GetArrayLength(), Is.EqualTo(0));
            Assert.That(section.GetProperty("isSuppressed").GetBoolean(), Is.False);
            Assert.That(section.GetProperty("isRebinding").GetBoolean(), Is.False);
            Assert.That(section.GetProperty("overrideCount").GetInt32(), Is.EqualTo(0));

            Assert.That(hub.TryGetNode("input.suppressed", out var toggleNode), Is.True);
            Assert.That(toggleNode!.Value.TryGetBool(out var disposedVal) && !disposedVal, Is.True);
            Assert.That(toggleNode.IsEnabled, Is.False);

            SignalCommandResult? toggleResult = null;
            SignalCommandResult? resetResult = null;
            Assert.DoesNotThrow(() => toggleResult = hub.SetValue("input.suppressed", true));
            Assert.DoesNotThrow(() => resetResult = hub.Invoke("input.resetBindings"));
            Assert.That(toggleResult!.IsSuccess, Is.False);
            Assert.That(resetResult!.IsSuccess, Is.False);
        }

        [Test]
        public void BindDebug_InvalidArguments_Throw()
        {
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).Build();
            using var hub = SignalHost.Create().Build();

            Assert.Throws<ArgumentNullException>(() => InputDebugExtensions.BindDebug(null!, hub));
            Assert.Throws<ArgumentNullException>(() => service.BindDebug(null!));
            Assert.Throws<ArgumentException>(() => service.BindDebug(hub, sectionName: null!));
            Assert.Throws<ArgumentException>(() => service.BindDebug(hub, sectionName: ""));
            Assert.Throws<ArgumentException>(() => service.BindDebug(hub, sectionName: "   "));
            Assert.Throws<ArgumentException>(() => service.BindDebug(hub, controlPrefix: null!));
            Assert.Throws<ArgumentException>(() => service.BindDebug(hub, controlPrefix: ""));
            Assert.Throws<ArgumentException>(() => service.BindDebug(hub, controlPrefix: "   "));
        }

        [Test]
        public void BindDebug_WhenExternalAssetDestroyed_CaptureSnapshotReportsDisposed()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, ownsAsset: false);
            using var hub = SignalHost.Create().Build();
            using var debugBinding = service.BindDebug(hub);

            UnityEngine.Object.DestroyImmediate(master.Asset);

            Assert.That(hub.TryGetSection("input", out var sectionSec), Is.True);
            var section = sectionSec!.Data!.Value;
            Assert.That(section.GetProperty("disposed").GetBoolean(), Is.True);
            Assert.That(section.GetProperty("activeMaps").GetArrayLength(), Is.EqualTo(0));
            Assert.That(section.GetProperty("overrideCount").GetInt32(), Is.EqualTo(0));
        }
    }
}
