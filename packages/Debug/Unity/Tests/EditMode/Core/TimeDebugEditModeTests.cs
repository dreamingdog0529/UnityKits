using System;
using System.Text.Json;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Signals;

namespace UnityKits.Time.Debug.Tests.EditMode
{
    [TimeChannels]
    public sealed partial class DebugEditModeTimeChannels
    {
        public sealed partial class GameplayChannel
        {
            public sealed partial class HudChannel { }
        }
    }

    [TestFixture]
    public sealed class TimeDebugEditModeTests
    {
        private const float Tolerance = 0.0001f;

        [Test]
        public async Task BindDebug_ControlsAndSnapshotAndDispose_WorkEndToEnd()
        {
            var time = new Time<DebugEditModeTimeChannels>();
            using var hub = SignalHost.Create().Build();

            var registration = time.BindDebug(hub, stepFrameDeltaTime: 0.25f);
            try
            {
                // コントロール操作: PauseAll -> StepFrame -> ResumeAll -> Channel Scale/Paused -> ResetAll
                Assert.That((await hub.InvokeAsync("time.pauseAll")).IsSuccess, Is.True);
                Assert.That(time.IsGloballyPaused, Is.True);

                Assert.That((await hub.InvokeAsync("time.stepFrame")).IsSuccess, Is.True);
                Assert.That(time.Channels.Gameplay.ElapsedTime, Is.EqualTo(0.25d).Within(Tolerance));

                Assert.That((await hub.InvokeAsync("time.resumeAll")).IsSuccess, Is.True);
                Assert.That(time.IsGloballyPaused, Is.False);

                Assert.That((await hub.SetValueAsync("time.Gameplay.scale", 0.5)).IsSuccess, Is.True);
                Assert.That(time.Channels.Gameplay.Scale, Is.EqualTo(0.5f).Within(Tolerance));
                Assert.That(time.Channels.Gameplay.Hud.EffectiveScale, Is.EqualTo(0.5f).Within(Tolerance));

                Assert.That((await hub.SetValueAsync("time.Gameplay.paused", true)).IsSuccess, Is.True);
                Assert.That(time.Channels.Gameplay.IsPaused, Is.True);

                // スナップショット JSON の内容検証
                hub.TryGetSection("time", out var section);
                Assert.That(section, Is.Not.Null);
                Assert.That(section!.Data.HasValue, Is.True);

                var root = section.Data!.Value;
                Assert.That(root.GetProperty("isGloballyPaused").GetBoolean(), Is.False);

                var channels = root.GetProperty("channels");
                Assert.That(channels.GetArrayLength(), Is.EqualTo(2));

                var gameplay = channels[0];
                Assert.That(gameplay.GetProperty("name").GetString(), Is.EqualTo("Gameplay"));
                Assert.That(gameplay.GetProperty("path").GetString(), Is.EqualTo("Gameplay"));
                Assert.That(gameplay.GetProperty("parentPath").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(gameplay.GetProperty("scale").GetSingle(), Is.EqualTo(0.5f).Within(Tolerance));
                Assert.That(gameplay.GetProperty("isPaused").GetBoolean(), Is.True);

                var hud = channels[1];
                Assert.That(hud.GetProperty("path").GetString(), Is.EqualTo("Gameplay.Hud"));
                Assert.That(hud.GetProperty("parentPath").GetString(), Is.EqualTo("Gameplay"));
                Assert.That(hud.GetProperty("isEffectivelyPaused").GetBoolean(), Is.True);

                Assert.That((await hub.InvokeAsync("time.resetAll")).IsSuccess, Is.True);
                Assert.That(time.Channels.Gameplay.Scale, Is.EqualTo(1f).Within(Tolerance));
                Assert.That(time.Channels.Gameplay.IsPaused, Is.False);
            }
            finally
            {
                registration.Dispose();
            }

            Assert.That(hub.TryGetSection("time", out _), Is.False);
        }

        [Test]
        public void BindDebug_InvalidArguments_ThrowExpectedExceptions()
        {
            var time = new Time<DebugEditModeTimeChannels>();
            using var hub = SignalHost.Create().Build();

            Assert.Throws<ArgumentNullException>(() => ((Time<DebugEditModeTimeChannels>)null!).BindDebug(hub));
            Assert.Throws<ArgumentNullException>(() => time.BindDebug(null!));
            Assert.Throws<ArgumentException>(() => time.BindDebug(hub, sectionName: " "));
            Assert.Throws<ArgumentException>(() => time.BindDebug(hub, controlPrefix: ""));

            Assert.Throws<ArgumentOutOfRangeException>(() => time.BindDebug(hub, maxScale: 0d));
            Assert.Throws<ArgumentOutOfRangeException>(() => time.BindDebug(hub, maxScale: -1d));
            Assert.Throws<ArgumentOutOfRangeException>(() => time.BindDebug(hub, maxScale: double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => time.BindDebug(hub, maxScale: double.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => time.BindDebug(hub, maxScale: double.MaxValue));

            Assert.Throws<ArgumentOutOfRangeException>(() => time.BindDebug(hub, scaleStep: -0.1d));
            Assert.Throws<ArgumentOutOfRangeException>(() => time.BindDebug(hub, scaleStep: double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => time.BindDebug(hub, scaleStep: double.PositiveInfinity));

            Assert.Throws<ArgumentOutOfRangeException>(() => time.BindDebug(hub, stepFrameDeltaTime: -0.1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => time.BindDebug(hub, stepFrameDeltaTime: float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                time.BindDebug(hub, stepFrameDeltaTime: float.PositiveInfinity)
            );
        }
    }
}
