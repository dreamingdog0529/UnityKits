using System;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using UnityKits.Debug;
using UnityKits.SignalRouter.Unity;

namespace UnityKits.SignalRouter.Debug.Tests.EditMode
{
    [TestFixture]
    public sealed class SignalRouterDebugEditModeTests
    {
        [Test]
        public void BindDebug_InvalidArguments_ThrowExpectedExceptions()
        {
            using var unityHost = UnitySignalHost.Create().Build().Start();
            var host = unityHost.Host;
            var hub = new DebugHub();

            Assert.Throws<ArgumentNullException>(() => ((SignalHost)null!).BindDebug(hub));
            Assert.Throws<ArgumentNullException>(() => host.BindDebug(null!));
            Assert.Throws<ArgumentException>(() => host.BindDebug(hub, ""));
            Assert.Throws<ArgumentException>(() => host.BindDebug(hub, "   "));
        }

        [Test]
        public void BindDebug_ReflectsDynamicState_SupportsCustomSectionName_AndRemovesOnDispose()
        {
            using var unityHost = UnitySignalHost.Create().Build().Start();
            var host = unityHost.Host;
            var hub = new DebugHub();

            var defaultReg = host.BindDebug(hub);
            var customReg = host.BindDebug(hub, "customRouter");

            try
            {
                var initialSection = hub.CaptureSection("signalRouter");
                Assert.That(initialSection, Is.Not.Null);
                Assert.That(initialSection!.Data.HasValue, Is.True);

                var initial = initialSection.Data!.Value;
                Assert.That(initial.GetProperty("revision").GetInt64(), Is.EqualTo(0L));
                Assert.That(initial.GetProperty("nodeCount").GetInt32(), Is.EqualTo(0));
                Assert.That(initial.GetProperty("pendingCommandCount").GetInt32(), Is.EqualTo(0));
                Assert.That(initial.GetProperty("isRecording").GetBoolean(), Is.False);
                Assert.That(initial.GetProperty("currentRecordingId").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(initial.GetProperty("lastRecordingId").ValueKind, Is.EqualTo(JsonValueKind.Null));

                using var btn = host.RegisterButton("debug.btn", () => { }, "Debug");
                var cmd = host.InvokeAsync("debug.btn");
                host.StartRecording("debug-rec");

                var activeSection = hub.CaptureSection("signalRouter");
                Assert.That(activeSection, Is.Not.Null);
                var active = activeSection!.Data!.Value;
                Assert.That(active.GetProperty("revision").GetInt64(), Is.EqualTo(1L));
                Assert.That(active.GetProperty("nodeCount").GetInt32(), Is.EqualTo(1));
                Assert.That(active.GetProperty("pendingCommandCount").GetInt32(), Is.EqualTo(1));
                Assert.That(active.GetProperty("isRecording").GetBoolean(), Is.True);
                Assert.That(active.GetProperty("currentRecordingId").GetString(), Is.EqualTo("debug-rec"));
                Assert.That(active.GetProperty("lastRecordingId").ValueKind, Is.EqualTo(JsonValueKind.Null));

                unityHost.ProcessFrame();
                Assert.That(cmd.IsCompleted, Is.True);
                Assert.That(cmd.Result.IsSuccess, Is.True);
                host.StopRecording();

                var customSection = hub.CaptureSection("customRouter");
                Assert.That(customSection, Is.Not.Null);
                var after = customSection!.Data!.Value;
                Assert.That(after.GetProperty("revision").GetInt64(), Is.EqualTo(2L));
                Assert.That(after.GetProperty("nodeCount").GetInt32(), Is.EqualTo(1));
                Assert.That(after.GetProperty("pendingCommandCount").GetInt32(), Is.EqualTo(0));
                Assert.That(after.GetProperty("isRecording").GetBoolean(), Is.False);
                Assert.That(after.GetProperty("currentRecordingId").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(after.GetProperty("lastRecordingId").GetString(), Is.EqualTo("debug-rec"));
            }
            finally
            {
                defaultReg.Dispose();
                Assert.That(hub.CaptureSection("signalRouter"), Is.Null);
                Assert.That(hub.CaptureSection("customRouter"), Is.Not.Null);

                customReg.Dispose();
                Assert.That(hub.CaptureSection("customRouter"), Is.Null);
                Assert.That(
                    hub.CaptureSnapshot().Sections.Any(s => s.Name == "signalRouter" || s.Name == "customRouter"),
                    Is.False
                );
            }
        }
    }
}
