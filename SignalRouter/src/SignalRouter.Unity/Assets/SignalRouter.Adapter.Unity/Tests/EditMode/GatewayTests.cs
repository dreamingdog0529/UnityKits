using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using SignalRouter.Codec.Recording;
using SignalRouter.Contracts;
using UnityEngine;
using UnityEngine.TestTools;

namespace SignalRouter.Adapter.Unity.Tests
{
    public sealed class GatewayTests
    {
        private sealed class HttpResult
        {
            internal int _status;
            internal string _body;
        }

        private string _storeDir;
        private FileArtifactStore _store;
        private CatalogSampleWorldInstance _world;
        private GatewayHost _gateway;

        [SetUp]
        public void SetUp()
        {
            _storeDir = Path.Combine(
                Path.GetTempPath(),
                "sr-gateway-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(_storeDir);
            _store = new FileArtifactStore(_storeDir);
        }

        [TearDown]
        public void TearDown()
        {
            _gateway?.Dispose();
            _gateway = null;
            _world?.Host.TearDown();
            _world = null;
            if (Directory.Exists(_storeDir))
            {
                Directory.Delete(_storeDir, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator NodesInvokeSetAndRecordReplayRoundTrip()
        {
            StartGateway(CatalogSampleWorldInstance.DefaultManifest);
            Assert.IsTrue(
                File.Exists(ConnectionFilePath),
                "The connection file is written at start."
            );

            var unauthorized = SendAsync("GET", "/nodes", auth: false);
            yield return DriveUntil(() => unauthorized.IsCompleted);
            Assert.AreEqual(401, unauthorized.Result._status);
            StringAssert.Contains("unauthorized", unauthorized.Result._body);

            var nodes = SendAsync("GET", "/nodes");
            yield return DriveUntil(() => nodes.IsCompleted);
            Assert.AreEqual(200, nodes.Result._status, nodes.Result._body);
            StringAssert.Contains("sample-button", nodes.Result._body);
            StringAssert.Contains("sample-slider", nodes.Result._body);
            StringAssert.Contains("\"valueFormat\"", nodes.Result._body);
            StringAssert.Contains("\"examples\"", nodes.Result._body);

            var unknown = SendAsync("POST", "/invoke", "{\"id\":\"no-such-control\"}");
            yield return DriveUntil(() => unknown.IsCompleted);
            Assert.AreEqual(404, unknown.Result._status);
            StringAssert.Contains("UnknownControl", unknown.Result._body);

            var recordStart = SendAsync("POST", "/record/start", "{}");
            yield return DriveUntil(() => recordStart.IsCompleted);
            Assert.AreEqual(200, recordStart.Result._status, recordStart.Result._body);
            StringAssert.Contains("\"state\":\"recording\"", recordStart.Result._body);

            var invoke = SendAsync("POST", "/invoke", "{\"id\":\"sample-button\"}");
            yield return DriveUntil(() => invoke.IsCompleted);
            Assert.AreEqual(200, invoke.Result._status, invoke.Result._body);
            StringAssert.Contains("\"outcome\":\"Succeeded\"", invoke.Result._body);
            Assert.AreEqual(1, _world.ButtonState.InvokeCount);

            var set = SendAsync("POST", "/set", "{\"id\":\"sample-slider\",\"value\":4.2}");
            yield return DriveUntil(() => set.IsCompleted);
            Assert.AreEqual(200, set.Result._status, set.Result._body);
            Assert.AreEqual(4.0, _world.Slider.Current, 1e-9);

            var recordStop = SendAsync("POST", "/record/stop", "{}");
            yield return DriveUntil(() => recordStop.IsCompleted);
            Assert.AreEqual(200, recordStop.Result._status, recordStop.Result._body);
            StringAssert.Contains("\"state\":\"closed\"", recordStop.Result._body);
            var recordingId = ExtractRecordingId(recordStop.Result._body);

            var replay = SendAsync("POST", "/replay", "{}");
            yield return DriveUntil(() => replay.IsCompleted);
            Assert.AreEqual(200, replay.Result._status, replay.Result._body);
            StringAssert.Contains("\"outcome\":\"Equal\"", replay.Result._body);

            // 違う環境でこの記録をリプレイしてはいけません。
            StopGateway();
            var otherManifest = new List<ManifestEntry>
            {
                new ManifestEntry("build", FieldValue.Of("sample-build-2")),
                new ManifestEntry("data-version", FieldValue.Of(3L)),
            };
            StartGateway(otherManifest);

            var refused = SendAsync("POST", "/replay", "{\"recording\":\"" + recordingId + "\"}");
            yield return DriveUntil(() => refused.IsCompleted);
            Assert.AreEqual(422, refused.Result._status, refused.Result._body);
            StringAssert.Contains("EnvironmentManifestMismatch", refused.Result._body);
        }

        [UnityTest]
        public IEnumerator InvokingAClosedControlAnswersTheRejectionReason()
        {
            StartGateway(CatalogSampleWorldInstance.DefaultManifest);

            // 最初の listing は、リスナーとスレッドプールのウォームアップにもなります。
            // DriveUntil の予算はフレーム単位で、実時間ではありません。冷えた状態での
            // 最初のリクエストは、遅いホストではフレームの予算を超えてしまうことがあります。
            var nodes = SendAsync("GET", "/nodes");
            yield return DriveUntil(() => nodes.IsCompleted);
            Assert.AreEqual(200, nodes.Result._status, nodes.Result._body);
            StringAssert.Contains("sample-button", nodes.Result._body);

            var close = SendAsync("POST", "/close", "{\"id\":\"sample-button\"}");
            yield return DriveUntil(() => close.IsCompleted);
            Assert.AreEqual(200, close.Result._status, close.Result._body);

            // close でボタンの利用可否がオフに反転したので、この invoke は
            // admission は通ってから dispatch で拒否されます。答えには汎用的な拒否ではなく、
            // カーネルの理由コードが入っていなければなりません。
            var invoke = SendAsync("POST", "/invoke", "{\"id\":\"sample-button\"}");
            yield return DriveUntil(() => invoke.IsCompleted);
            Assert.AreEqual(409, invoke.Result._status, invoke.Result._body);
            StringAssert.Contains("\"code\":\"CapabilityUnavailable\"", invoke.Result._body);
            Assert.AreEqual(0, _world.ButtonState.InvokeCount);
        }

        [UnityTest]
        public IEnumerator RecordStopWithoutAnOpenRecordingConflicts()
        {
            StartGateway(CatalogSampleWorldInstance.DefaultManifest);
            var stop = SendAsync("POST", "/record/stop", "{}");
            yield return DriveUntil(() => stop.IsCompleted);
            Assert.AreEqual(409, stop.Result._status);
            StringAssert.Contains("RecordingNotOpen", stop.Result._body);
        }

        [UnityTest]
        public IEnumerator NonObjectJsonRootIsABadRequestNotAnInternalError()
        {
            StartGateway(CatalogSampleWorldInstance.DefaultManifest);

            foreach (var body in new[] { "[]", "null", "42", "\"text\"" })
            {
                var invoke = SendAsync("POST", "/invoke", body);
                yield return DriveUntil(() => invoke.IsCompleted);
                Assert.AreEqual(
                    400,
                    invoke.Result._status,
                    "body: " + body + " -> " + invoke.Result._body
                );
                StringAssert.Contains("InvalidJson", invoke.Result._body);
            }

            var replay = SendAsync("POST", "/replay", "[]");
            yield return DriveUntil(() => replay.IsCompleted);
            Assert.AreEqual(400, replay.Result._status, replay.Result._body);
            StringAssert.Contains("InvalidJson", replay.Result._body);
        }

#if UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX
        [DllImport("libc", SetLastError = true)]
        private static extern int stat(string path, byte[] buffer);

        [Test]
        public void ConnectionFileIsReadableOnlyByItsOwner()
        {
            StartGateway(CatalogSampleWorldInstance.DefaultManifest);
            Assert.IsTrue(File.Exists(ConnectionFilePath));

            // Linux x86_64 の struct stat では st_mode がオフセット24にあります。
            var buffer = new byte[144];
            Assert.AreEqual(
                0,
                stat(ConnectionFilePath, buffer),
                "stat failed for the connection file."
            );
            var mode = BitConverter.ToUInt32(buffer, 24) & 0x1FFu;
            Assert.AreEqual(
                0x180u,
                mode,
                "The connection file must be owner read/write only (0600)."
            );
        }
#endif

        [UnityTest]
        public IEnumerator OversizedBodyIsRejectedWithPayloadTooLarge()
        {
            StartGateway(CatalogSampleWorldInstance.DefaultManifest, options =>
                options.MaxRequestBodyBytes = 64
            );

            var body = "{\"id\":\"sample-button\",\"padding\":\"" + new string('x', 256) + "\"}";
            var invoke = SendAsync("POST", "/invoke", body);
            yield return DriveUntil(() => invoke.IsCompleted);
            Assert.AreEqual(413, invoke.Result._status, invoke.Result._body);
            StringAssert.Contains("PayloadTooLarge", invoke.Result._body);
            Assert.AreEqual(0, _world.ButtonState.InvokeCount);
        }

        [UnityTest]
        public IEnumerator FullPendingQueueRejectsNewRequestsWithTooManyRequests()
        {
            StartGateway(CatalogSampleWorldInstance.DefaultManifest, options =>
                options.MaxPendingRequests = 1
            );

            var first = SendAsync("GET", "/nodes");
            yield return new WaitForSecondsRealtime(1f);
            Assert.IsFalse(first.IsCompleted, "The first request should still be queued.");

            var second = SendAsync("GET", "/nodes");
            yield return new WaitForSecondsRealtime(1f);
            Assert.IsTrue(
                second.IsCompleted,
                "The overflowing request should be answered, not queued."
            );
            Assert.AreEqual(429, second.Result._status, second.Result._body);
            StringAssert.Contains("Overloaded", second.Result._body);

            yield return DriveUntil(() => first.IsCompleted);
            Assert.AreEqual(200, first.Result._status, first.Result._body);
        }

        [UnityTest]
        public IEnumerator ProcessPendingHonoursThePerFrameBudget()
        {
            StartGateway(CatalogSampleWorldInstance.DefaultManifest, options =>
                options.MaxRequestsPerFrame = 1
            );

            var requests = new[]
            {
                SendAsync("GET", "/nodes"),
                SendAsync("GET", "/nodes"),
                SendAsync("GET", "/nodes"),
            };
            yield return new WaitForSecondsRealtime(1f);

            _gateway.ProcessPending();
            yield return new WaitForSecondsRealtime(0.5f);

            var completed = 0;
            foreach (var request in requests)
            {
                if (request.IsCompleted)
                {
                    completed++;
                }
            }

            Assert.AreEqual(
                1,
                completed,
                "One ProcessPending call must start at most the per-frame budget."
            );

            yield return DriveUntil(() => requests[2].IsCompleted);
            foreach (var request in requests)
            {
                Assert.AreEqual(200, request.Result._status, request.Result._body);
            }
        }

        [UnityTest]
        public IEnumerator TimedOutSubmissionReportsItsRequestIdAndMayStillComplete()
        {
            StartGateway(CatalogSampleWorldInstance.DefaultManifest, options =>
                options.OperationTimeout = TimeSpan.Zero
            );

            var invoke = SendAsync("POST", "/invoke", "{\"id\":\"sample-button\"}");
            yield return DriveUntil(() => invoke.IsCompleted);
            Assert.AreEqual(504, invoke.Result._status, invoke.Result._body);
            StringAssert.Contains("RequestTimeout", invoke.Result._body);
            StringAssert.Contains("\"request\":\"gw-1\"", invoke.Result._body);

            var status = SendAsync("GET", "/request?id=gw-1");
            yield return DriveUntil(() => status.IsCompleted);
            Assert.AreEqual(200, status.Result._status, status.Result._body);
            StringAssert.Contains("\"status\":\"Terminal\"", status.Result._body);
            StringAssert.Contains("\"outcome\":\"Succeeded\"", status.Result._body);
            Assert.AreEqual(1, _world.ButtonState.InvokeCount);
        }

        [UnityTest]
        public IEnumerator TimedOutRecordStartIsTrackedIndependentlyOfTheHttpWaiter()
        {
            StartGateway(CatalogSampleWorldInstance.DefaultManifest, options =>
                options.OperationTimeout = TimeSpan.Zero
            );

            var start = SendAsync("POST", "/record/start", "{}");
            yield return DriveUntil(() => start.IsCompleted);
            Assert.AreEqual(504, start.Result._status, start.Result._body);
            StringAssert.Contains("RequestTimeout", start.Result._body);
            var recordingId = ExtractRecordingId(start.Result._body);

            var nodes = SendAsync("GET", "/nodes");
            yield return DriveUntil(() => nodes.IsCompleted);
            Assert.AreEqual(200, nodes.Result._status, nodes.Result._body);

            var stop = SendAsync("POST", "/record/stop", "{}");
            yield return DriveUntil(() => stop.IsCompleted);
            Assert.AreEqual(504, stop.Result._status, stop.Result._body);
            Assert.AreEqual(recordingId, ExtractRecordingId(stop.Result._body));

            var nodesAgain = SendAsync("GET", "/nodes");
            yield return DriveUntil(() => nodesAgain.IsCompleted);
            Assert.AreEqual(200, nodesAgain.Result._status, nodesAgain.Result._body);

            var stopAgain = SendAsync("POST", "/record/stop", "{}");
            yield return DriveUntil(() => stopAgain.IsCompleted);
            Assert.AreEqual(409, stopAgain.Result._status, stopAgain.Result._body);
            StringAssert.Contains("RecordingNotOpen", stopAgain.Result._body);
        }

        private string ConnectionFilePath => Path.Combine(_storeDir, "signalrouter.json");

        private void StartGateway(
            IReadOnlyList<ManifestEntry> manifest,
            Action<GatewayOptions> configure = null
        )
        {
            _world = CatalogSampleWorldInstance.Create(store: _store, manifest: manifest);
            var options = new GatewayOptions { Port = 0, ConnectionFilePath = ConnectionFilePath };
            configure?.Invoke(options);
            _gateway = new GatewayHost(_world, options);
            _gateway.Start();
        }

        private void StopGateway()
        {
            _gateway.Dispose();
            _gateway = null;
            _world.Host.TearDown();
            _world = null;
        }

        private IEnumerator DriveUntil(Func<bool> done)
        {
            var frames = 0;
            while (!done() && frames++ < 3000)
            {
                _world.Host.PumpHost.DriveFrame();
                _gateway.ProcessPending();
                yield return null;
            }

            Assert.IsTrue(
                done(),
                "The gateway operation did not complete within the frame budget."
            );
        }

        private Task<HttpResult> SendAsync(
            string method,
            string path,
            string json = null,
            bool auth = true
        )
        {
            var url = _gateway.Url + path;
            var token = _gateway.Token;
            return Task.Run(() =>
            {
                var request = (HttpWebRequest)WebRequest.Create(url);
                request.Method = method;
                if (auth)
                {
                    request.Headers["Authorization"] = "Bearer " + token;
                }

                if (json != null)
                {
                    var bytes = Encoding.UTF8.GetBytes(json);
                    request.ContentType = "application/json";
                    request.ContentLength = bytes.Length;
                    using (var stream = request.GetRequestStream())
                    {
                        stream.Write(bytes, 0, bytes.Length);
                    }
                }

                try
                {
                    using (var response = (HttpWebResponse)request.GetResponse())
                    {
                        return Read(response);
                    }
                }
                catch (WebException exception) when (exception.Response != null)
                {
                    using (var response = (HttpWebResponse)exception.Response)
                    {
                        return Read(response);
                    }
                }
            });
        }

        private static HttpResult Read(HttpWebResponse response)
        {
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                return new HttpResult
                {
                    _status = (int)response.StatusCode,
                    _body = reader.ReadToEnd(),
                };
            }
        }

        private static string ExtractRecordingId(string body)
        {
            const string marker = "\"recording\":\"";
            var start = body.IndexOf(marker, StringComparison.Ordinal);
            Assert.IsTrue(start >= 0, "No recording id in: " + body);
            start += marker.Length;
            var end = body.IndexOf('"', start);
            return body.Substring(start, end - start);
        }
    }
}
