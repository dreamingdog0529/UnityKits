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
                .Signals.BeginScope()
                .Button("menu.play", () => clicks++, "Play")
                .Slider("audio.volume", new SignalRange(0, 10, 0.5), () => volume, v => volume = v, "Volume");

            var beforeSnapshot = unityHost.Signals.CaptureSnapshot();
            var invokeTask = unityHost.Signals.InvokeAsync("menu.play");
            var sliderTask = unityHost.Signals.SetValueAsync("audio.volume", SignalValue.From(4.2));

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
            Assert.That(afterSnapshot.Digest, Is.Not.EqualTo(beforeSnapshot.Digest));
            Assert.That(afterSnapshot.TryGetNode("audio.volume", out var volumeNode), Is.True);
            Assert.That(volumeNode, Is.Not.Null);
            Assert.That(volumeNode!.Value.TryGetDouble(out var snapshotVolume), Is.True);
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
            Assert.That(store.TryLoad("unity-smoke", out var loaded), Is.True);
            Assert.That(loaded, Is.Not.Null);

            var replayedClicks = 0;
            var replayResult = SignalReplayer
                .ReplayAsync(store, "unity-smoke", () =>
                {
                    var replayHost = SignalHost.Create().WithImmediateExecution(false).Build();
                    replayHost.RegisterButton("btn.go", () => replayedClicks++, "Go");
                    return replayHost;
                })
                .GetAwaiter()
                .GetResult();

            Assert.That(replayResult.IsMatch, Is.True);
            Assert.That(replayResult.Status, Is.EqualTo(SignalReplayStatus.Matched));
            Assert.That(replayResult.CompletedSteps, Is.EqualTo(1));
            Assert.That(replayResult.TotalSteps, Is.EqualTo(1));
            Assert.That(replayedClicks, Is.EqualTo(1));
        }

        [Test]
        public void WithHttpServer_ProcessesHttpRequestsAndDeletesConnectionFileOnDispose()
        {
            var connectionFilePath = Path.Combine(
                Path.GetTempPath(),
                "unitykits-debug-test-" + Guid.NewGuid().ToString("N") + ".json"
            );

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
                var statusTask = client.GetStatusAsync();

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

                var status = JsonSerializer.Deserialize<DebugStatusDto>(response.Body, DebugHttpJson.Options);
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
            }
        }

        [Test]
        public void WithHttpServer_RespectsMaxRequestsPerStep_WhenMaxHttpRequestsPerFrameUnset()
        {
            using var unityHost = UnityDebugHost
                .Create()
                .WithHttpServer(http => http.WithMaxRequestsPerStep(1))
                .Build()
                .Start();

            Assert.That(unityHost.HttpServer, Is.Not.Null);

            using var client = new DebugHttpClient(unityHost.HttpServer!.Endpoint, unityHost.HttpServer.Token);
            var tasks = new[]
            {
                client.GetStatusAsync(),
                client.GetStatusAsync(),
                client.GetStatusAsync(),
                client.GetStatusAsync(),
            };

            // Give the loopback listener thread time to enqueue all four requests before stepping.
            Thread.Sleep(100);

            // ProcessFrame calls ProcessPendingRequests before and after Host.ProcessPending,
            // so with MaxRequestsPerStep(1) and no WithMaxHttpRequestsPerFrame override,
            // at most 2 HTTP requests can be handled in a single frame.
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
