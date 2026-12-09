using System;
using NUnit.Framework;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Tests
{
    public sealed class DebugSignalExtensionsTests
    {
        [Test]
        public void BindSignalHost_ExposesSection_AndUpdatesLiveState()
        {
            var hub = new DebugHub();
            using var signals = SignalHost.Create().Build();

            var value = 10.0;
            using var reg = signals.RegisterSlider("game/score", new SignalRange(0, 100), () => value, v => value = v);

            using var binding = hub.BindSignalHost(signals);

            var section = hub.CaptureSection("signals");
            Assert.That(section, Is.Not.Null);
            Assert.That(section!.Data.HasValue, Is.True);
            var data = section.Data!.Value;
            Assert.That(data.GetProperty("nodeCount").GetInt32(), Is.EqualTo(1));
            Assert.That(data.GetProperty("pendingCommandCount").GetInt32(), Is.EqualTo(0));
            Assert.That(data.GetProperty("isRecording").GetBoolean(), Is.False);

            signals.StartRecording("rec-1");
            var recordingSection = hub.CaptureSection("signals")!.Data!.Value;
            Assert.That(recordingSection.GetProperty("isRecording").GetBoolean(), Is.True);
            Assert.That(recordingSection.GetProperty("currentRecordingId").GetString(), Is.EqualTo("rec-1"));

            signals.StopRecording();
            var stoppedSection = hub.CaptureSection("signals")!.Data!.Value;
            Assert.That(stoppedSection.GetProperty("isRecording").GetBoolean(), Is.False);
            Assert.That(stoppedSection.GetProperty("lastRecordingId").GetString(), Is.EqualTo("rec-1"));
        }

        [Test]
        public void BindDebug_WithCustomSectionName_UsesCustomName()
        {
            var hub = new DebugHub();
            using var signals = SignalHost.Create().Build();
            using var binding = signals.BindDebug(hub, "customSignals");

            Assert.That(hub.CaptureSection("customSignals"), Is.Not.Null);
        }

        [Test]
        public void BindSignalHost_NullArguments_Throw()
        {
            var hub = new DebugHub();
            using var signals = SignalHost.Create().Build();

            Assert.Throws<ArgumentNullException>(() => DebugSignalExtensions.BindSignalHost(null!, signals));
            Assert.Throws<ArgumentNullException>(() => hub.BindSignalHost(null!));
            Assert.Throws<ArgumentException>(() => hub.BindSignalHost(signals, "  "));
        }
    }
}
