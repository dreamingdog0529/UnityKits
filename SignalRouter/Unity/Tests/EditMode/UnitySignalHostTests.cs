using NUnit.Framework;

namespace UnityKits.SignalRouter.Unity.Tests
{
    public sealed class UnitySignalHostTests
    {
        [Test]
        public void ProcessFrame_ExecutesQueuedCommandsAndUpdatesSnapshot()
        {
            using var unityHost = new UnitySignalHost();
            var clicks = 0;
            var volume = 1.0;

            using var r1 = unityHost.Host.RegisterButton("menu.play", () => clicks++, "Play");
            using var r2 = unityHost.Host.RegisterSlider("audio.volume", new SignalRange(0, 10, 0.5), () => volume, v => volume = v, "Volume");

            unityHost.Start();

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
            using var unityHost = new UnitySignalHost(new UnitySignalHostOptions { RecordingStore = store });
            var clicks = 0;
            using var reg = unityHost.Host.RegisterButton("btn.go", () => clicks++, "Go");
            unityHost.Start();

            unityHost.Host.StartRecording("unity-smoke");
            var task = unityHost.Host.InvokeAsync("btn.go");
            unityHost.ProcessFrame();
            Assert.That(task.Result.IsSuccess, Is.True);
            var recording = unityHost.Host.StopRecording();

            Assert.That(recording.Steps.Count, Is.EqualTo(1));
            Assert.That(store.TryLoad("unity-smoke", out var loaded), Is.True);
            Assert.That(loaded, Is.Not.Null);
        }
    }
}
