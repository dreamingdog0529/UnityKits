using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using R3;
using UnityKits.Debug;
using UnityKits.SignalRouter.Debug;

namespace UnityKits.SignalRouter.Unity.Tests
{
    public sealed class UnitySignalHostTests
    {
        [Test]
        public void ProcessFrame_ExecutesQueuedCommandsAndUpdatesSnapshot()
        {
            using var unityHost = UnitySignalHost.Create().Build().Start();
            var clicks = 0;
            var volume = 1.0;

            using var scope = unityHost
                .Host.BeginScope()
                .Button("menu.play", () => clicks++, "Play")
                .Slider("audio.volume", new SignalRange(0, 10, 0.5), () => volume, v => volume = v, "Volume");

            var invokeTask = unityHost.Host.InvokeAsync("menu.play");
            var sliderTask = unityHost.Host.SetValueAsync("audio.volume", SignalValue.From(4.2));

            Assert.That(invokeTask.IsCompleted, Is.False);
            Assert.That(unityHost.ProcessFrame(), Is.GreaterThanOrEqualTo(2));

            Assert.That(invokeTask.IsCompleted, Is.True);
            Assert.That(invokeTask.Result.IsSuccess, Is.True);
            Assert.That(clicks, Is.EqualTo(1));

            Assert.That(sliderTask.IsCompleted, Is.True);
            Assert.That(sliderTask.Result.IsSuccess, Is.True);
            Assert.That(volume, Is.EqualTo(4.0).Within(1e-9));
        }

        [Test]
        public void RecordingAndReplay_WorksWithUnitySignalHost()
        {
            var store = new InMemorySignalRecordingStore();
            using var unityHost = UnitySignalHost.Create().WithRecordingStore(store).Build().Start();
            var clicks = 0;
            using var reg = unityHost.Host.RegisterButton("btn.go", () => clicks++, "Go");

            unityHost.Host.StartRecording("unity-smoke");
            var task = unityHost.Host.InvokeAsync("btn.go");
            unityHost.ProcessFrame();
            Assert.That(task.Result.IsSuccess, Is.True);
            var recording = unityHost.Host.StopRecording();

            Assert.That(recording.Steps.Count, Is.EqualTo(1));
            Assert.That(store.TryLoad("unity-smoke", out var loaded), Is.True);
            Assert.That(loaded, Is.Not.Null);
        }

        [Test]
        public void OptionalAdapters_R3_And_Debug_WorkWithUnitySignalHost()
        {
            using var unityHost = UnitySignalHost.Create().WithMaxCommandsPerFrame(16).Build().Start();
            var host = unityHost.Host;

            var revisions = new List<long>();
            using var r3Sub = host.ObserveRevision(replayCurrent: true).Subscribe(revisions.Add);

            var debugHub = new DebugHub();
            using var debugSub = host.BindDebug(debugHub);

            using var btn = host.RegisterButton("test.btn", () => { }, "Test");
            var snapshot = debugHub.CaptureSnapshot();
            Assert.That(snapshot.Sections.Any(s => s.Name == "signalRouter"), Is.True);
            Assert.That(revisions.Count, Is.EqualTo(2));
            Assert.That(revisions[0], Is.EqualTo(0L));
            Assert.That(revisions[1], Is.EqualTo(1L));
        }
    }
}
