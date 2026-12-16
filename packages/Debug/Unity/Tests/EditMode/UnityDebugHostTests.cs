using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Debug.Http;
using UnityKits.Debug.Signals;
using UnityKits.Debug.Unity;

namespace UnityKits.Debug.Tests
{
    [TestFixture]
    public sealed class UnityDebugHostTests
    {
        [Test]
        public void ProcessFrame_ExecutesQueuedCommandsAndUpdatesSnapshot()
        {
            using var unityHost = UnityDebugHost.Create().Build().Start();
            var clicks = 0;
            var volume = 1.0;

            using var scope = unityHost
                .Signals.Scope()
                .AddButton("menu.play", () => clicks++, "Play")
                .AddSlider("audio.volume", 0, 10, () => volume, v => volume = v, step: 0.5, label: "Volume")
                .Build();

            var beforeSnapshot = unityHost.Signals.CaptureSnapshot();
            var invokeTask = unityHost.Signals.InvokeAsync("menu.play");
            var sliderTask = unityHost.Signals.SetValueAsync("audio.volume", SignalValue.From(4.0));

            Assert.That(invokeTask.IsCompleted, Is.False);
            Assert.That(sliderTask.IsCompleted, Is.False);
            Assert.That(unityHost.ProcessFrame(), Is.EqualTo(2));

            Assert.That(invokeTask.IsCompleted, Is.True);
            Assert.That(invokeTask.Result.IsSuccess, Is.True);
            Assert.That(clicks, Is.EqualTo(1));

            Assert.That(sliderTask.IsCompleted, Is.True);
            Assert.That(sliderTask.Result.IsSuccess, Is.True);
            Assert.That(volume, Is.EqualTo(4.0).Within(1e-9));

            var afterSnapshot = unityHost.Signals.CaptureSnapshot();
            Assert.That(afterSnapshot.Revision, Is.GreaterThan(beforeSnapshot.Revision));
            Assert.That(afterSnapshot.TryGetNode("audio.volume", out var volumeNode), Is.True);
            Assert.That(volumeNode, Is.Not.Null);
            Assert.That(volumeNode!.Value.TryGetNumber(out var snapshotVolume), Is.True);
            Assert.That(snapshotVolume, Is.EqualTo(4.0).Within(1e-9));
        }

        [Test]
        public void RecordingAndReplay_WorksWithUnityDebugHost()
        {
            var store = new InMemorySignalRecordingStore();
            using var unityHost = UnityDebugHost.Create().WithRecordingStore(store).Build().Start();
            var clicks = 0;
            using var reg = unityHost.Signals.RegisterButton("btn.go", () => clicks++, "Go");

            unityHost.Signals.StartRecording("unity-smoke");
            var task = unityHost.Signals.InvokeAsync("btn.go");
            Assert.That(unityHost.ProcessFrame(), Is.EqualTo(1));
            Assert.That(task.Result.IsSuccess, Is.True);
            var recording = unityHost.Signals.StopRecording();

            Assert.That(recording.Steps.Count, Is.EqualTo(1));
            Assert.That(store.TryGet("unity-smoke", out var loaded), Is.True);
            Assert.That(loaded, Is.Not.Null);

            var replayedClicks = 0;
            using var replayHost = SignalHost.Create().Build();
            using var replayReg = replayHost.RegisterButton("btn.go", () => replayedClicks++, "Go");
            var replayResult = SignalReplayer.ReplayAsync(replayHost, loaded!).GetAwaiter().GetResult();

            Assert.That(replayResult.IsSuccess, Is.True);
            Assert.That(replayResult.Steps.Count, Is.EqualTo(1));
            Assert.That(replayedClicks, Is.EqualTo(1));
        }

        [Test]
        public void WithHttpServer_ProcessesHttpRequestsAndDeletesConnectionFileOnDispose()
        {
            var connectionDir = Path.Combine(
                Path.GetTempPath(),
                "unitykits-debug-test-" + Guid.NewGuid().ToString("N")
            );
            var connectionFilePath = Path.Combine(connectionDir, DebugConnectionFile.DefaultFileName);

            try
            {
                using var unityHost = UnityDebugHost
                    .Create()
                    .WithHttpServer(http => http.WithConnectionFile(connectionFilePath))
                    .Build()
                    .Start();

                Assert.That(unityHost.IsStarted, Is.True);
                Assert.That(unityHost.HttpServer, Is.Not.Null);
                Assert.That(unityHost.HttpServer!.IsStarted, Is.True);
                Assert.That(File.Exists(connectionFilePath), Is.True);
                Assert.That(DebugConnectionFile.TryRead(connectionFilePath, out var connInfo), Is.True);
                Assert.That(connInfo, Is.Not.Null);

                using var btn = unityHost.Signals.RegisterButton("btn.status", () => { }, "Status");

                using var client = new DebugHttpClient(unityHost.HttpServer.Endpoint, unityHost.HttpServer.Token);
                var statusTask = client.GetHealthAsync();

                for (var i = 0; i < 400 && !statusTask.IsCompleted; i++)
                {
                    unityHost.ProcessFrame();
                    if (!statusTask.IsCompleted)
                    {
                        Thread.Sleep(5);
                    }
                }

                Assert.That(statusTask.IsCompleted, Is.True);
                var response = statusTask.GetAwaiter().GetResult();
                Assert.That(response.IsSuccessStatusCode, Is.True);
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

                var status = response.Deserialize<DebugHealthResponse>();
                Assert.That(status, Is.Not.Null);
                Assert.That(status!.ProtocolVersion, Is.EqualTo(DebugConnectionFile.CurrentProtocolVersion));
                Assert.That(status.NodeCount, Is.EqualTo(1));
                Assert.That(status.Revision, Is.EqualTo(1L));

                unityHost.Dispose();
                Assert.That(File.Exists(connectionFilePath), Is.False);
            }
            finally
            {
                DebugConnectionFile.Delete(connectionFilePath);
                if (Directory.Exists(connectionDir))
                {
                    Directory.Delete(connectionDir, recursive: true);
                }
            }
        }

        [Test]
        public void WithHttpServer_UnsafeRemoteOrWeakConfig_FailsBeforeStartWithoutExposingServer()
        {
            const string strongHexToken = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

            using var plainLanHost = UnityDebugHost
                .Create()
                .WithHttpServer(http =>
                    http.WithBindAddress("http://192.168.1.10:8080/")
                        .WithAllowNonLoopback(true)
                        .WithBearerToken(strongHexToken)
                        .WithAuthFailureLimit(5, TimeSpan.FromSeconds(30))
                )
                .Build();

            Assert.Throws<ArgumentException>(() => plainLanHost.Start());
            Assert.That(plainLanHost.IsStarted, Is.False);
            Assert.That(plainLanHost.HttpServer, Is.Null);

            using var weakSecretHost = UnityDebugHost
                .Create()
                .WithHttpServer(http =>
                    http.WithBindAddress("https://192.168.1.10:8443/")
                        .WithAllowNonLoopback(true)
                        .WithBearerToken("weak-token")
                        .WithAuthFailureLimit(5, TimeSpan.FromSeconds(30))
                )
                .Build();

            var ex = Assert.Throws<ArgumentException>(() => weakSecretHost.Start());
            Assert.That(ex!.Message, Does.Not.Contain("weak-token"));
            Assert.That(weakSecretHost.IsStarted, Is.False);
            Assert.That(weakSecretHost.HttpServer, Is.Null);
        }

        [Test]
        public void WithHttpServer_RespectsMaxRequestsPerStep()
        {
            using var unityHost = UnityDebugHost
                .Create()
                .WithHttpServer(builder => builder.WithMaxRequestsPerStep(1))
                .Build()
                .Start();

            Assert.That(unityHost.HttpServer, Is.Not.Null);

            using var client = new DebugHttpClient(unityHost.HttpServer!.Endpoint, unityHost.HttpServer.Token);
            var tasks = new[]
            {
                client.GetHealthAsync(),
                client.GetHealthAsync(),
                client.GetHealthAsync(),
                client.GetHealthAsync(),
            };

            // Give the loopback listener thread time to enqueue all four requests before stepping.
            Thread.Sleep(100);

            var firstFrameProcessed = unityHost.ProcessFrame();
            Assert.That(firstFrameProcessed, Is.InRange(1, 2));

            var remainingIncomplete = 0;
            for (var i = 0; i < tasks.Length; i++)
            {
                if (!tasks[i].IsCompleted)
                {
                    remainingIncomplete++;
                }
            }

            Assert.That(remainingIncomplete, Is.GreaterThanOrEqualTo(2));

            for (var i = 0; i < 400; i++)
            {
                var allDone = true;
                for (var t = 0; t < tasks.Length; t++)
                {
                    if (!tasks[t].IsCompleted)
                    {
                        allDone = false;
                        break;
                    }
                }

                if (allDone)
                {
                    break;
                }

                unityHost.ProcessFrame();
                Thread.Sleep(5);
            }

            for (var i = 0; i < tasks.Length; i++)
            {
                Assert.That(tasks[i].IsCompleted, Is.True);
                Assert.That(tasks[i].GetAwaiter().GetResult().StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }
        }

        [Test]
        public void MaxCommandsPerFrame_CarriesOverRemainingCommandsToNextFrame()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => UnityDebugHost.Create().WithMaxCommandsPerFrame(0));

            using var unityHost = UnityDebugHost.Create().WithMaxCommandsPerFrame(2).Build().Start();
            var count = 0;
            using var reg = unityHost.Signals.RegisterButton("btn.step", () => count++, "Step");

            var t1 = unityHost.Signals.InvokeAsync("btn.step");
            var t2 = unityHost.Signals.InvokeAsync("btn.step");
            var t3 = unityHost.Signals.InvokeAsync("btn.step");

            Assert.That(unityHost.ProcessFrame(), Is.EqualTo(2));
            Assert.That(count, Is.EqualTo(2));
            Assert.That(t1.IsCompleted, Is.True);
            Assert.That(t2.IsCompleted, Is.True);
            Assert.That(t3.IsCompleted, Is.False);

            Assert.That(unityHost.ProcessFrame(), Is.EqualTo(1));
            Assert.That(count, Is.EqualTo(3));
            Assert.That(t3.IsCompleted, Is.True);
            Assert.That(t3.Result.IsSuccess, Is.True);
        }

        [Test]
        public void Lifecycle_DoubleStart_StartAfterDispose_AndDoubleDispose_BehaveAsExpected()
        {
            var unityHost = UnityDebugHost.Create().Build();
            Assert.That(unityHost.IsStarted, Is.False);
            Assert.That(unityHost.ProcessFrame(), Is.EqualTo(0));

            unityHost.Start();
            Assert.That(unityHost.IsStarted, Is.True);
            Assert.Throws<InvalidOperationException>(() => unityHost.Start());

            unityHost.Dispose();
            Assert.That(unityHost.IsStarted, Is.False);
            Assert.That(unityHost.ProcessFrame(), Is.EqualTo(0));
            Assert.DoesNotThrow(() => unityHost.Dispose());
            Assert.Throws<ObjectDisposedException>(() => unityHost.Start());
        }

        [Test]
        public void DebugHostBehaviour_BindValidation_FrameDriving_AndOnDestroy_WorkAsExpected()
        {
            var updateMethod = typeof(DebugHostBehaviour).GetMethod(
                "Update",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            var lateUpdateMethod = typeof(DebugHostBehaviour).GetMethod(
                "LateUpdate",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            var onDestroyMethod = typeof(DebugHostBehaviour).GetMethod(
                "OnDestroy",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            Assert.That(updateMethod, Is.Not.Null);
            Assert.That(lateUpdateMethod, Is.Not.Null);
            Assert.That(onDestroyMethod, Is.Not.Null);

            var go = new GameObject("DebugHostBehaviourTests");
            var unityHost = UnityDebugHost.Create().Build();
            try
            {
                var behaviour = go.AddComponent<DebugHostBehaviour>();

                Assert.Throws<ArgumentNullException>(() => behaviour.Bind(null!));
                Assert.DoesNotThrow(() => updateMethod!.Invoke(behaviour, null));
                Assert.DoesNotThrow(() => lateUpdateMethod!.Invoke(behaviour, null));

                behaviour.Bind(unityHost);
                Assert.Throws<InvalidOperationException>(() => behaviour.Bind(unityHost));

                var clicks = 0;
                using var reg = unityHost.Signals.RegisterButton("btn.beh", () => clicks++, "Behaviour");

                var beforeStartTask = unityHost.Signals.InvokeAsync("btn.beh");
                updateMethod!.Invoke(behaviour, null);
                Assert.That(beforeStartTask.IsCompleted, Is.False);
                Assert.That(clicks, Is.EqualTo(0));

                unityHost.Start();
                updateMethod.Invoke(behaviour, null);
                Assert.That(beforeStartTask.IsCompleted, Is.True);
                Assert.That(clicks, Is.EqualTo(1));

                var lateTask = unityHost.Signals.InvokeAsync("btn.beh");
                lateUpdateMethod!.Invoke(behaviour, null);
                Assert.That(lateTask.IsCompleted, Is.True);
                Assert.That(clicks, Is.EqualTo(2));

                onDestroyMethod!.Invoke(behaviour, null);
                UnityEngine.Object.DestroyImmediate(go);
                go = null!;

                Assert.That(unityHost.IsStarted, Is.False);
                Assert.Throws<ObjectDisposedException>(() => unityHost.Start());
            }
            finally
            {
                if (go != null)
                {
                    UnityEngine.Object.DestroyImmediate(go);
                }

                unityHost.Dispose();
            }
        }
    }
}
