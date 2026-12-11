using System;
using System.Text.Json;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityKits.Debug.Signals;
using UnityKits.Input.Tests;

namespace UnityKits.Input.Debug.Tests
{
    public sealed class InputDebugExtensionsTests
    {
        [Test]
        public async Task BindDebug_CapturesSnapshotAndControlsSuppressAndReset()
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
                Assert.That(inputSection.GetProperty("deviceMode").GetString(), Is.EqualTo("AnyDevice"));
                Assert.That(inputSection.GetProperty("activeDeviceFamily").GetString(), Is.Not.Null);
                Assert.That(inputSection.GetProperty("activeControlScheme").GetString(), Is.Not.Null);
                Assert.That(inputSection.GetProperty("hasLostDevice").GetBoolean(), Is.False);
                Assert.That(inputSection.GetProperty("hasUnsavedAdjustments").GetBoolean(), Is.False);

                service.Adjustments.VibrationScale = 0.4f;
                hub.TryGetSection("input", out var afterAdjustSec);
                Assert.That(afterAdjustSec!.Data!.Value.GetProperty("hasUnsavedAdjustments").GetBoolean(), Is.True);

                var toggleResult = await hub.SetValueAsync("input.suppressed", true);
                Assert.That(toggleResult.IsSuccess, Is.True);
                Assert.That(service.IsSuppressed, Is.True);

                var resetResult = await hub.InvokeAsync("input.resetBindings");
                Assert.That(resetResult.IsSuccess, Is.True);

                Assert.That(hub.TryGetSection("input", out var afterResetSec), Is.True);
                var afterReset = afterResetSec!.Data!.Value;
                Assert.That(afterReset.GetProperty("overrideCount").GetInt32(), Is.EqualTo(0));

                var unSuppressResult = await hub.SetValueAsync("input.suppressed", false);
                Assert.That(unSuppressResult.IsSuccess, Is.True);
                Assert.That(service.IsSuppressed, Is.False);
            }
        }

        [Test]
        public async Task BindDebug_DisposeWhileSuppressed_ReleasesDebugSuppress()
        {
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("Player").Build();
            using var hub = SignalHost.Create().Build();
            var debugBinding = service.BindDebug(hub);

            var toggleResult = await hub.SetValueAsync("input.suppressed", true);
            Assert.That(toggleResult.IsSuccess, Is.True);
            Assert.That(service.IsSuppressed, Is.True);

            debugBinding.Dispose();

            Assert.That(service.IsSuppressed, Is.False);
        }

        [Test]
        public async Task BindDebug_ExternalSuppress_IsIsolatedFromDebugToggleAndPreservedAfterDispose()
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

                var enableResult = await hub.SetValueAsync("input.suppressed", true);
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
        public async Task BindDebug_AfterServiceDispose_ReportsDisposedAndDoesNotThrowOnCommands()
        {
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("Player").Build();
            using var hub = SignalHost.Create().Build();
            using var debugBinding = service.BindDebug(hub);

            Assert.That((await hub.SetValueAsync("input.suppressed", true)).IsSuccess, Is.True);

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

            var toggleResult = await hub.SetValueAsync("input.suppressed", true);
            var resetResult = await hub.InvokeAsync("input.resetBindings");
            Assert.That(toggleResult.IsSuccess, Is.False);
            Assert.That(resetResult.IsSuccess, Is.False);
        }

        [Test]
        public void BindDebug_InvalidArguments_Throw()
        {
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).Build();
            using var hub = SignalHost.Create().Build();

            Assert.Throws<ArgumentNullException>(() => InputDebugExtensions.BindDebug((InputService)null!, hub));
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

        [Test]
        public async Task BindDebug_Session_CapturesPlayersControlsSuppressAllAndHandlesDispose()
        {
            using var template = new TestInputMaster();
            using var session = InputSession.FromTemplate(template.Asset).WithMaxPlayers(6).Build();
            using var hub = SignalHost.Create().Build();

            Assert.Throws<ArgumentNullException>(() => InputDebugExtensions.BindDebug((InputSession)null!, hub));
            Assert.Throws<ArgumentNullException>(() => session.BindDebug(null!));
            Assert.Throws<ArgumentException>(() => session.BindDebug(hub, sectionName: ""));
            Assert.Throws<ArgumentException>(() => session.BindDebug(hub, controlPrefix: "   "));

            using var debugBinding = session.BindDebug(hub);

            var pad = InputSystem.AddDevice<Gamepad>();
            try
            {
                var player = session.Join(pad);

                Assert.That(hub.TryGetSection("inputSession", out var sectionSec), Is.True);
                var data = sectionSec!.Data!.Value;
                Assert.That(data.GetProperty("disposed").GetBoolean(), Is.False);
                Assert.That(data.GetProperty("maxPlayers").GetInt32(), Is.EqualTo(6));
                Assert.That(data.GetProperty("playerCount").GetInt32(), Is.EqualTo(1));
                Assert.That(data.GetProperty("players").GetArrayLength(), Is.EqualTo(1));
                Assert.That(data.GetProperty("players")[0].GetProperty("playerIndex").GetInt32(), Is.EqualTo(0));
                Assert.That(data.GetProperty("players")[0].GetProperty("isSuppressed").GetBoolean(), Is.False);

                var suppressResult = await hub.SetValueAsync("inputSession.suppressed", true);
                Assert.That(suppressResult.IsSuccess, Is.True);
                Assert.That(player.Input.IsSuppressed, Is.True);

                var resumeResult = await hub.SetValueAsync("inputSession.suppressed", false);
                Assert.That(resumeResult.IsSuccess, Is.True);
                Assert.That(player.Input.IsSuppressed, Is.False);

                session.Dispose();

                Assert.That(hub.TryGetSection("inputSession", out var disposedSec), Is.True);
                Assert.That(disposedSec!.Data!.Value.GetProperty("disposed").GetBoolean(), Is.True);
                Assert.That(disposedSec.Data!.Value.GetProperty("playerCount").GetInt32(), Is.EqualTo(0));
                Assert.That((await hub.SetValueAsync("inputSession.suppressed", true)).IsSuccess, Is.False);
            }
            finally
            {
                if (pad.added)
                    InputSystem.RemoveDevice(pad);
                InputSession.ResetStaticState();
            }
        }
    }
}
