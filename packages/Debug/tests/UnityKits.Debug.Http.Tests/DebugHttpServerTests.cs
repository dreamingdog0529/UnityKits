using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Cli;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Http.Tests
{
    public sealed class DebugHttpServerTests
    {
        private const string CliSecretToken = "top-secret-cli-token-value-9999";
        private static readonly string[] _helpArgs = { "--help" };
        private static readonly string[] _versionArgs = { "--version" };
        private static readonly string[] _statusArgs = { "status" };
        private static readonly string[] _conflictingTokenArgs =
        {
            "--url",
            "http://127.0.0.1:18081/",
            "--token",
            CliSecretToken,
            "--token",
            "other-secret",
            "status",
        };
        private static readonly string[] _remoteHttpsNoFlagArgs =
        {
            "--url",
            "https://debug.example.com:8443/",
            "--token",
            CliSecretToken,
            "status",
        };
        private static readonly string[] _remoteHttpsWithFlagArgs =
        {
            "--allow-remote",
            "--url",
            "https://debug.example.com:8443/",
            "--token",
            CliSecretToken,
            "status",
        };
        private static readonly string[] _remotePlainHttpArgs =
        {
            "--allow-remote",
            "--url",
            "http://debug.example.com:8080/",
            "--token",
            CliSecretToken,
            "status",
        };

        private static HttpClient CreateAuthorizedClient(DebugHttpServer server)
        {
            var client = new HttpClient { BaseAddress = server.Endpoint };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", server.Token);
            return client;
        }

        private static async Task<(int Code, string Out, string Err)> RunCliAsync(
            DebugHttpServer server,
            params string[] args
        )
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var fullArgs = new string[args.Length + 4];
            fullArgs[0] = "--url";
            fullArgs[1] = server.Endpoint.ToString();
            fullArgs[2] = "--token";
            fullArgs[3] = server.Token;
            Array.Copy(args, 0, fullArgs, 4, args.Length);
            var code = await Program.RunAsync(fullArgs, stdout, stderr);
            return (code, stdout.ToString().Trim(), stderr.ToString().Trim());
        }

        [Test]
        public async Task AutoDispatch_ServesHealthSnapshotSectionsNodesCommandsAndRecordingsOverHttp()
        {
            using var host = SignalHost.Create().Build();
            var paused = false;
            var scale = 1.0;
            var invokedCount = 0;

            using var reg = host.Scope()
                .AddSection("time", () => new { paused, scale })
                .AddButton("time.step", () => invokedCount++)
                .AddToggle("time.paused", () => paused, v => paused = v)
                .AddSlider("time.scale", 0, 4, () => scale, v => scale = v, step: 0.5)
                .Build();

            using var server = DebugHttpServer.Create(host).WithAutoDispatch().Build().Start();
            using var client = CreateAuthorizedClient(server);

            // Health
            var healthResp = await client.GetAsync("/v1/health");
            Assert.That(healthResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await healthResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("protocolVersion").GetInt32(), Is.EqualTo(1));
                Assert.That(doc.RootElement.GetProperty("sectionCount").GetInt32(), Is.EqualTo(1));
                Assert.That(doc.RootElement.GetProperty("nodeCount").GetInt32(), Is.EqualTo(3));
            }

            // Snapshot
            var snapResp = await client.GetAsync("/v1/snapshot");
            Assert.That(snapResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await snapResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("sections").GetArrayLength(), Is.EqualTo(1));
                Assert.That(doc.RootElement.GetProperty("nodes").GetArrayLength(), Is.EqualTo(3));
            }

            // Invoke command
            var invokeResp = await client.PostAsync(
                "/v1/commands",
                new StringContent(
                    "{\"nodeId\":\"time.step\",\"action\":\"invoke\",\"wait\":true}",
                    Encoding.UTF8,
                    "application/json"
                )
            );
            Assert.That(invokeResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(invokedCount, Is.EqualTo(1));

            // Set slider and toggle values
            var setScaleResp = await client.PostAsync(
                "/v1/commands",
                new StringContent(
                    "{\"nodeId\":\"time.scale\",\"action\":\"set-value\",\"arguments\":{\"value\":2.5},\"wait\":true}",
                    Encoding.UTF8,
                    "application/json"
                )
            );
            Assert.That(setScaleResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(scale, Is.EqualTo(2.5));

            var setPausedResp = await client.PostAsync(
                "/v1/commands",
                new StringContent(
                    "{\"nodeId\":\"time.paused\",\"action\":\"set-value\",\"arguments\":{\"value\":true},\"wait\":true}",
                    Encoding.UTF8,
                    "application/json"
                )
            );
            Assert.That(setPausedResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(paused, Is.True);

            // Verify section reflects updated state
            var sectionResp = await client.GetAsync("/v1/sections/time");
            Assert.That(sectionResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await sectionResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("data").GetProperty("paused").GetBoolean(), Is.True);
                Assert.That(doc.RootElement.GetProperty("data").GetProperty("scale").GetDouble(), Is.EqualTo(2.5));
            }

            // Invalid value -> Rejected(ValidationFailed)
            var invalidResp = await client.PostAsync(
                "/v1/commands",
                new StringContent(
                    "{\"nodeId\":\"time.scale\",\"action\":\"set-value\",\"arguments\":{\"value\":999},\"wait\":true}",
                    Encoding.UTF8,
                    "application/json"
                )
            );
            Assert.That(invalidResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await invalidResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("rejected"));
                Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo("OutOfRange"));
            }

            // Not found -> 404 for GET, Failed(NodeNotFound) for command
            var missingSectionResp = await client.GetAsync("/v1/sections/does-not-exist");
            Assert.That(missingSectionResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            var missingNodeResp = await client.GetAsync("/v1/nodes/missing");
            Assert.That(missingNodeResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            var missingCommandNodeResp = await client.PostAsync(
                "/v1/commands",
                new StringContent(
                    "{\"nodeId\":\"missing\",\"action\":\"invoke\",\"wait\":true}",
                    Encoding.UTF8,
                    "application/json"
                )
            );
            Assert.That(missingCommandNodeResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await missingCommandNodeResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("rejected"));
                Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo("NodeNotFound"));
            }
        }

        [Test]
        public async Task Cli_EndToEndCommandsAndConnectionFile_WorkAsExpected()
        {
            using var host = SignalHost.Create().WithRecordingStore(new InMemorySignalRecordingStore()).Build();
            var paused = false;
            var invoked = 0;
            var closed = false;
            using var reg = host.Scope()
                .AddSection("game", () => new { paused, invoked })
                .AddButton("game.step", () => invoked++, "Step")
                .AddToggle("game.paused", () => paused, v => paused = v, "Paused")
                .AddDialog("ui.modal", () => closed = true, "Modal")
                .Build();

            var connDir = Path.Combine(Path.GetTempPath(), $"unitykits-debug-test-{Guid.NewGuid():N}");
            var connFile = Path.Combine(connDir, DebugConnectionFile.DefaultFileName);
            try
            {
                using var server = DebugHttpServer
                    .Create(host)
                    .WithAutoDispatch()
                    .WithConnectionFile(connFile)
                    .Build()
                    .Start();

                Assert.That(File.Exists(connFile), Is.True);

                var status = await RunCliAsync(server, "status");
                Assert.That(status.Code, Is.EqualTo(0), status.Err);
                Assert.That(status.Out, Does.Contain("\"sectionCount\":1"));
                Assert.That(status.Out, Does.Contain("\"nodeCount\":3"));

                var sections = await RunCliAsync(server, "sections");
                Assert.That(sections.Code, Is.EqualTo(0), sections.Err);
                Assert.That(sections.Out, Does.Contain("game"));

                var nodes = await RunCliAsync(server, "nodes");
                Assert.That(nodes.Code, Is.EqualTo(0), nodes.Err);
                Assert.That(nodes.Out, Does.Contain("game.step"));

                var node = await RunCliAsync(server, "node", "game.step");
                Assert.That(node.Code, Is.EqualTo(0), node.Err);
                Assert.That(node.Out, Does.Contain("\"id\":\"game.step\""));

                var recordStart = await RunCliAsync(server, "record", "start", "--id", "run-1");
                Assert.That(recordStart.Code, Is.EqualTo(0), recordStart.Err);

                var invoke = await RunCliAsync(server, "invoke", "game.step");
                Assert.That(invoke.Code, Is.EqualTo(0), invoke.Err);
                Assert.That(invoked, Is.EqualTo(1));

                var set = await RunCliAsync(server, "set", "game.paused", "true");
                Assert.That(set.Code, Is.EqualTo(0), set.Err);
                Assert.That(paused, Is.True);

                var close = await RunCliAsync(server, "close", "ui.modal");
                Assert.That(close.Code, Is.EqualTo(0), close.Err);
                Assert.That(closed, Is.True);

                var recordStop = await RunCliAsync(server, "record", "stop");
                Assert.That(recordStop.Code, Is.EqualTo(0), recordStop.Err);
                Assert.That(recordStop.Out, Does.Contain("\"recordingId\":\"run-1\""));

                var recordings = await RunCliAsync(server, "recordings");
                Assert.That(recordings.Code, Is.EqualTo(0), recordings.Err);
                Assert.That(recordings.Out, Does.Contain("run-1"));

                var replay = await RunCliAsync(server, "replay", "--id", "run-1");
                Assert.That(replay.Code, Is.EqualTo(0), replay.Err);
                Assert.That(invoked, Is.EqualTo(2));

                var sec = await RunCliAsync(server, "section", "game");
                Assert.That(sec.Code, Is.EqualTo(0), sec.Err);
                Assert.That(sec.Out, Does.Contain("\"paused\":true"));

                var snap = await RunCliAsync(server, "snapshot", "--section", "game");
                Assert.That(snap.Code, Is.EqualTo(0), snap.Err);
                Assert.That(snap.Out, Does.Contain("\"name\":\"game\""));

                var wait = await RunCliAsync(server, "wait", "game.paused", "--value", "true", "--timeout", "500");
                Assert.That(wait.Code, Is.EqualTo(0), wait.Err);
                Assert.That(wait.Out, Does.Contain("\"matched\":true"));

                // Connection file resolution
                using var connOut = new StringWriter();
                using var connErr = new StringWriter();
                var connCode = await Program.RunAsync(
                    new[] { "--connection-file", connFile, "status" },
                    connOut,
                    connErr
                );
                Assert.That(connCode, Is.EqualTo(0), connErr.ToString());
                Assert.That(connOut.ToString(), Does.Contain("\"status\":\"ok\""));

                // Help & Version & Invalid command
                using var helpOut = new StringWriter();
                using var helpErr = new StringWriter();
                Assert.That(await Program.RunAsync(_helpArgs, helpOut, helpErr), Is.EqualTo(0));
                Assert.That(helpOut.ToString(), Does.Contain("unitykits-debug"));

                using var verOut = new StringWriter();
                using var verErr = new StringWriter();
                Assert.That(await Program.RunAsync(_versionArgs, verOut, verErr), Is.EqualTo(0));
                Assert.That(verOut.ToString().Trim(), Is.Not.Empty);

                var badCmd = await RunCliAsync(server, "unknown-command");
                Assert.That(badCmd.Code, Is.EqualTo(2));
            }
            finally
            {
                if (File.Exists(connFile))
                {
                    File.Delete(connFile);
                }

                if (Directory.Exists(connDir))
                {
                    Directory.Delete(connDir, recursive: true);
                }
            }

            Assert.That(File.Exists(connFile), Is.False);
        }

        [Test]
        public async Task PumpMode_ExecutesRequestsOnCallerThread()
        {
            using var host = SignalHost.Create().WithImmediateExecution(false).Build();
            var observedThreadId = -1;
            var pumpThreadId = -1;

            using var reg = host.RegisterSection("thread", () =>
            {
                observedThreadId = Environment.CurrentManagedThreadId;
                return JsonSerializer.SerializeToElement(new { threadId = observedThreadId });
            });

            using var server = DebugHttpServer.Create(host).WithAutoDispatch(false).Build().Start();
            using var client = CreateAuthorizedClient(server);
            using var stopPump = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var pumpReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var processedOne = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var pumpThread = new Thread(() =>
            {
                pumpThreadId = Environment.CurrentManagedThreadId;
                pumpReady.TrySetResult();
                var spin = new SpinWait();
                while (!stopPump.IsCancellationRequested)
                {
                    if (server.ProcessPendingRequests() > 0)
                    {
                        processedOne.TrySetResult();
                        break;
                    }

                    spin.SpinOnce();
                }
            })
            {
                IsBackground = true,
            };
            pumpThread.Start();

            try
            {
                await pumpReady.Task.WaitAsync(TimeSpan.FromSeconds(2));
                using var response = await client.GetAsync("/v1/sections/thread", stopPump.Token);
                await processedOne.Task.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(pumpThreadId, Is.Not.EqualTo(-1));
                Assert.That(observedThreadId, Is.EqualTo(pumpThreadId));
            }
            finally
            {
                stopPump.Cancel();
                pumpThread.Join(TimeSpan.FromSeconds(2));
            }
        }

        [Test]
        public async Task BearerToken_RejectsUnauthorizedAndAcceptsAuthorized()
        {
            using var host = SignalHost.Create().Build();
            using var server = DebugHttpServer
                .Create(host)
                .WithAutoDispatch()
                .WithBearerToken("secret-token-123")
                .Build()
                .Start();
            using var client = new HttpClient { BaseAddress = server.Endpoint };

            var noAuth = await client.GetAsync("/v1/health");
            Assert.That(noAuth.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(noAuth.Headers.WwwAuthenticate.ToString(), Does.Contain("Bearer"));

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");
            var wrongAuth = await client.GetAsync("/v1/health");
            Assert.That(wrongAuth.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "secret-token-123");
            var okAuth = await client.GetAsync("/v1/health");
            Assert.That(okAuth.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        [Test]
        public async Task Endpoints_SectionsNodesSnapshotQueryAndUtf8Body_WorkAsExpected()
        {
            using var host = SignalHost.Create().Build();
            var name = "初期";
            var invoked = 0;
            using var reg = host.Scope()
                .AddSection("player", () => new { name })
                .AddSection("audio", () => new { volume = 0.5 })
                .AddInput("player.name", () => name, v => name = v)
                .AddButton("group/action", () => invoked++)
                .Build();

            using var server = DebugHttpServer.Create(host).WithAutoDispatch().Build().Start();
            using var client = CreateAuthorizedClient(server);

            // GET /v1/sections
            var sectionsResp = await client.GetAsync("/v1/sections");
            Assert.That(sectionsResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await sectionsResp.Content.ReadAsStringAsync()))
            {
                var arr = doc.RootElement.GetProperty("sections");
                Assert.That(arr.GetArrayLength(), Is.EqualTo(2));
                Assert.That(arr[0].GetProperty("name").GetString(), Is.EqualTo("audio"));
                Assert.That(arr[1].GetProperty("name").GetString(), Is.EqualTo("player"));
            }

            // GET /v1/nodes
            var nodesResp = await client.GetAsync("/v1/nodes");
            Assert.That(nodesResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await nodesResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("nodes").GetArrayLength(), Is.EqualTo(2));
            }

            // GET /v1/snapshot?section=audio and missing
            var singleSnap = await client.GetAsync("/v1/snapshot?section=audio");
            Assert.That(singleSnap.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await singleSnap.Content.ReadAsStringAsync()))
            {
                Assert.That(
                    doc.RootElement.GetProperty("sections")[0].GetProperty("name").GetString(),
                    Is.EqualTo("audio")
                );
            }

            var missingSnap = await client.GetAsync("/v1/snapshot?section=unknown");
            Assert.That(missingSnap.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            // POST UTF-8 Japanese JSON without explicit charset in Content-Type
            using var rawContent = new ByteArrayContent(
                Encoding.UTF8.GetBytes(
                    "{\"nodeId\":\"player.name\",\"action\":\"set-value\",\"arguments\":{\"value\":\"勇者\"},\"wait\":true}"
                )
            );
            rawContent.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            var setJpResp = await client.PostAsync("/v1/commands", rawContent);
            Assert.That(setJpResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(name, Is.EqualTo("勇者"));

            // Slash in node ID
            var slashNodeResp = await client.GetAsync("/v1/nodes/group/action");
            Assert.That(slashNodeResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var slashInvokeResp = await client.PostAsync(
                "/v1/commands",
                new StringContent(
                    "{\"nodeId\":\"group/action\",\"action\":\"invoke\",\"wait\":true}",
                    Encoding.UTF8,
                    "application/json"
                )
            );
            Assert.That(slashInvokeResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(invoked, Is.EqualTo(1));
        }

        [Test]
        public async Task SecurityAndErrorResponses_OriginHostMethodNotAllowedAndStatusMapping()
        {
            using var host = SignalHost.Create().Build();
            using var reg = host.Scope()
                .AddButton("disabled", () => { }, isEnabled: () => false)
                .AddButton("broken", () => throw new InvalidOperationException("boom"))
                .Build();

            using var server = DebugHttpServer
                .Create(host)
                .WithAutoDispatch()
                .WithBearerToken("top-secret")
                .WithMaxRequestBodyBytes(128)
                .Build()
                .Start();
            using var client = CreateAuthorizedClient(server);

            // Origin header -> 403
            using (var originReq = new HttpRequestMessage(HttpMethod.Get, "/v1/health"))
            {
                originReq.Headers.Add("Origin", "http://evil.example");
                var originResp = await client.SendAsync(originReq);
                Assert.That(originResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            }

            // Mismatched Host header -> 403
            using (var tcp = new TcpClient())
            {
                await tcp.ConnectAsync(IPAddress.Loopback, server.Endpoint.Port);
                using var stream = tcp.GetStream();
                var rawRequest =
                    $"GET http://127.0.0.1:{server.Endpoint.Port}/v1/health HTTP/1.1\r\n"
                    + $"Host: evil.example:{server.Endpoint.Port}\r\n"
                    + "Authorization: Bearer top-secret\r\n"
                    + "Connection: close\r\n\r\n";
                var reqBytes = Encoding.ASCII.GetBytes(rawRequest);
                await stream.WriteAsync(reqBytes);
                using var reader = new StreamReader(stream, Encoding.ASCII);
                var statusLine = await reader.ReadLineAsync();
                Assert.That(statusLine, Does.Contain("403"));
            }

            // 405 Method Not Allowed
            var wrongMethod = await client.PostAsync("/v1/health", new StringContent(string.Empty));
            Assert.That(wrongMethod.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            Assert.That(wrongMethod.Content.Headers.Allow, Contains.Item("GET"));

            // 413 Payload Too Large
            var tooLarge = await client.PostAsync(
                "/v1/commands",
                new StringContent("{\"value\":\"" + new string('a', 200) + "\"}", Encoding.UTF8, "application/json")
            );
            Assert.That(tooLarge.StatusCode, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));

            // Disabled -> Rejected(NodeDisabled)
            var notInteractable = await client.PostAsync(
                "/v1/commands",
                new StringContent(
                    "{\"nodeId\":\"disabled\",\"action\":\"invoke\",\"wait\":true}",
                    Encoding.UTF8,
                    "application/json"
                )
            );
            Assert.That(notInteractable.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await notInteractable.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("rejected"));
                Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo("NodeDisabled"));
            }

            // Broken -> Failed(ExecutionException)
            var opFailed = await client.PostAsync(
                "/v1/commands",
                new StringContent(
                    "{\"nodeId\":\"broken\",\"action\":\"invoke\",\"wait\":true}",
                    Encoding.UTF8,
                    "application/json"
                )
            );
            Assert.That(opFailed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await opFailed.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("failed"));
                Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo("OperationFailed"));
            }

            // 404 Unknown Route
            var unknownRoute = await client.GetAsync("/no-such-route");
            Assert.That(unknownRoute.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }

        [Test]
        public async Task PumpMode_TimeoutAndDisposeAsync_Return504AndStopCleanly()
        {
            using var host = SignalHost.Create().Build();
            await using var server = DebugHttpServer
                .Create(host)
                .WithAutoDispatch(false)
                .WithRequestTimeout(TimeSpan.FromMilliseconds(150))
                .Build()
                .Start();
            using var client = CreateAuthorizedClient(server);

            var resp = await client.GetAsync("/v1/health");
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.GatewayTimeout));
        }

        [Test]
        public void Builder_ValidationChecks()
        {
            using var host = SignalHost.Create().Build();
            Assert.Throws<ArgumentNullException>(() => DebugHttpServer.Create(null!));
            Assert.Throws<ArgumentException>(() => DebugHttpServer.Create(host).WithBindAddress("   "));
            Assert.Throws<ArgumentOutOfRangeException>(() => DebugHttpServer.Create(host).WithMaxQueuedRequests(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => DebugHttpServer.Create(host).WithMaxRequestBodyBytes(0));
            Assert.Throws<ArgumentException>(() =>
                DebugHttpServer.Create(host).WithBindAddress("http://0.0.0.0:12345/").Build()
            );
        }

        [Test]
        public async Task MethodNotAllowed_Returns405WithAllowHeader_ForGetAndPostRoutes()
        {
            using var host = SignalHost.Create().Build();
            using var server = DebugHttpServer.Create(host).WithAutoDispatch().Build().Start();
            using var client = CreateAuthorizedClient(server);

            var postHealth = await client.PostAsync("/v1/health", new StringContent(string.Empty));
            Assert.That(postHealth.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            Assert.That(postHealth.Content.Headers.Allow, Contains.Item("GET"));

            var getCommands = await client.GetAsync("/v1/commands");
            Assert.That(getCommands.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            Assert.That(getCommands.Content.Headers.Allow, Contains.Item("POST"));

            var getCancel = await client.GetAsync("/v1/commands/cmd-1/cancel");
            Assert.That(getCancel.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            Assert.That(getCancel.Content.Headers.Allow, Contains.Item("POST"));
        }

        [Test]
        public async Task AutoDispatch_UnhandledExceptionReturns500Json_AndTimeoutReturns504()
        {
            using var host = SignalHost.Create().WithImmediateExecution(false).Build();
            var shouldThrow = false;
            using var boomReg = host.RegisterToggle(
                "val.boom",
                () => shouldThrow ? throw new InvalidOperationException("getter exploded") : false,
                _ => { },
                "Boom"
            );
            shouldThrow = true;
            using var btnReg = host.RegisterButton("btn.slow", () => { }, "Slow");

            using var server = DebugHttpServer
                .Create(host)
                .WithAutoDispatch()
                .WithRequestTimeout(TimeSpan.FromMilliseconds(120))
                .Build()
                .Start();
            using var client = CreateAuthorizedClient(server);

            var errorResp = await client.GetAsync("/v1/nodes/val.boom");
            Assert.That(errorResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var errorBody = await errorResp.Content.ReadAsStringAsync();
            Assert.That(errorBody, Does.Contain("getter exploded"));

            // SignalHost.ProcessPending is never called, so waitForCompletion times out with 504.
            var timeoutResp = await client.PostAsync(
                "/v1/commands",
                new StringContent(
                    "{\"nodeId\":\"btn.slow\",\"action\":\"invoke\",\"wait\":true}",
                    Encoding.UTF8,
                    "application/json"
                )
            );
            Assert.That(timeoutResp.StatusCode, Is.EqualTo(HttpStatusCode.GatewayTimeout));
            var timeoutBody = await timeoutResp.Content.ReadAsStringAsync();
            Assert.That(timeoutBody, Does.Contain("RequestTimeout"));
        }

        [Test]
        public async Task NodesQuery_OutOfRangeNumericKind_Returns400()
        {
            using var host = SignalHost.Create().Build();
            using var server = DebugHttpServer.Create(host).WithAutoDispatch().Build().Start();
            using var client = CreateAuthorizedClient(server);

            var resp = await client.GetAsync("/v1/nodes?kind=999");
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var body = await resp.Content.ReadAsStringAsync();
            Assert.That(body, Does.Contain("InvalidQuery"));
        }

        [Test]
        public async Task PostCommand_WaitFalse_SurvivesHttpResponseAndCompletesOnProcessPending()
        {
            using var host = SignalHost.Create().WithImmediateExecution(false).Build();
            var invoked = 0;
            using var reg = host.RegisterButton("btn.async", () => invoked++, "Async");

            using var server = DebugHttpServer
                .Create(host)
                .WithAutoDispatch()
                .WithRequestTimeout(TimeSpan.FromMilliseconds(150))
                .Build()
                .Start();
            using var client = CreateAuthorizedClient(server);

            var resp = await client.PostAsync(
                "/v1/commands",
                new StringContent(
                    "{\"nodeId\":\"btn.async\",\"action\":\"invoke\",\"wait\":false}",
                    Encoding.UTF8,
                    "application/json"
                )
            );
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
            string commandId;
            using (var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync()))
            {
                commandId = doc.RootElement.GetProperty("commandId").GetString()!;
            }

            // Wait past the HTTP request timeout to verify the queued command was not bound to the request CTS.
            await Task.Delay(250);
            Assert.That(host.ProcessPending(), Is.EqualTo(1));
            Assert.That(invoked, Is.EqualTo(1));

            var getResp = await client.GetAsync($"/v1/commands/{commandId}");
            Assert.That(getResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await getResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("succeeded"));
            }
        }

        [Test]
        public async Task Security_HostHeaderWithUserInfoOrPath_Returns403()
        {
            using var host = SignalHost.Create().Build();
            using var server = DebugHttpServer
                .Create(host)
                .WithAutoDispatch()
                .WithBearerToken("top-secret")
                .Build()
                .Start();

            string[] badHosts =
            {
                $"evil.example@127.0.0.1:{server.Endpoint.Port}",
                $"localhost:{server.Endpoint.Port}/path",
            };

            foreach (var badHost in badHosts)
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(IPAddress.Loopback, server.Endpoint.Port);
                using var stream = tcp.GetStream();
                var rawRequest =
                    $"GET http://127.0.0.1:{server.Endpoint.Port}/v1/health HTTP/1.1\r\n"
                    + $"Host: {badHost}\r\n"
                    + "Authorization: Bearer top-secret\r\n"
                    + "Connection: close\r\n\r\n";
                var reqBytes = Encoding.ASCII.GetBytes(rawRequest);
                await stream.WriteAsync(reqBytes);
                using var reader = new StreamReader(stream, Encoding.ASCII);
                var statusLine = await reader.ReadLineAsync();
                Assert.That(statusLine, Does.Contain("403"), $"Host '{badHost}' should be rejected.");
            }
        }

        [Test]
        public async Task Replay_IntoRecordingHostWithoutFactory_Returns409()
        {
            var store = new InMemorySignalRecordingStore();
            using var host = SignalHost.Create().WithRecordingStore(store).Build();
            using var reg = host.RegisterButton("btn.rec", () => { }, "Rec");

            host.StartRecording("rec-1");
            await host.InvokeAsync("btn.rec");
            host.StopRecording();

            using var server = DebugHttpServer.Create(host).WithAutoDispatch().Build().Start();
            using var client = CreateAuthorizedClient(server);

            host.StartRecording("rec-active");
            var resp = await client.PostAsync(
                "/v1/replay",
                new StringContent("{\"recordingId\":\"rec-1\"}", Encoding.UTF8, "application/json")
            );
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var body = await resp.Content.ReadAsStringAsync();
            Assert.That(body, Does.Contain("AlreadyRecording"));
        }

        [Test]
        public async Task Cli_PartialCredentialsAndConflictingOptions_ReturnExitCode2WithoutLeakingToken()
        {
            var connDir = Path.Combine(Path.GetTempPath(), $"unitykits-cli-test-{Guid.NewGuid():N}");
            var connFile = Path.Combine(connDir, DebugConnectionFile.DefaultFileName);
            try
            {
                DebugConnectionFile.Write(
                    connFile,
                    new DebugConnectionInfo
                    {
                        ProtocolVersion = DebugConnectionFile.CurrentProtocolVersion,
                        ProcessId = Environment.ProcessId,
                        Url = "http://127.0.0.1:18081/",
                        Port = 18081,
                        Token = "file-token-value",
                        StartedAtUtc = DateTimeOffset.UtcNow,
                    }
                );

                // Env token only + connection file URL must fail without falling back.
                Assert.That(CliOptions.TryParse(_statusArgs, out var envTokenOnly, out _), Is.True);
                var envTokenResolved = envTokenOnly.TryResolveConnection(out _, out _, out var envTokenError, name =>
                    name switch
                    {
                        "UNITYKITS_DEBUG_TOKEN" => CliSecretToken,
                        "UNITYKITS_DEBUG_CONNECTION_FILE" => connFile,
                        _ => null,
                    }
                );
                Assert.That(envTokenResolved, Is.False);
                Assert.That(envTokenError, Is.Not.Null.And.Not.Empty);
                Assert.That(envTokenError, Does.Not.Contain(CliSecretToken));

                // Env URL only + connection file token must fail without falling back.
                Assert.That(CliOptions.TryParse(_statusArgs, out var envUrlOnly, out _), Is.True);
                var envUrlResolved = envUrlOnly.TryResolveConnection(out _, out _, out var envUrlError, name =>
                    name switch
                    {
                        "UNITYKITS_DEBUG_URL" => "http://127.0.0.1:18081/",
                        "UNITYKITS_DEBUG_CONNECTION_FILE" => connFile,
                        _ => null,
                    }
                );
                Assert.That(envUrlResolved, Is.False);
                Assert.That(envUrlError, Is.Not.Null.And.Not.Empty);

                // CLI --token only + --connection-file must fail with exit code 2 and never print token.
                using (var stdout = new StringWriter())
                using (var stderr = new StringWriter())
                {
                    var code = await Program.RunAsync(
                        new[] { "--token", CliSecretToken, "--connection-file", connFile, "status" },
                        stdout,
                        stderr
                    );
                    Assert.That(code, Is.EqualTo(2));
                    Assert.That(stderr.ToString(), Does.Not.Contain(CliSecretToken));
                }

                // Conflicting duplicate --token options must fail with exit code 2 and never print token.
                using (var stdout = new StringWriter())
                using (var stderr = new StringWriter())
                {
                    var code = await Program.RunAsync(_conflictingTokenArgs, stdout, stderr);
                    Assert.That(code, Is.EqualTo(2));
                    Assert.That(stderr.ToString(), Does.Not.Contain(CliSecretToken));
                    Assert.That(stderr.ToString(), Does.Not.Contain("other-secret"));
                }

                // Connection file containing a remote HTTPS URL is rejected even with --allow-remote.
                DebugConnectionFile.Write(
                    connFile,
                    new DebugConnectionInfo
                    {
                        ProtocolVersion = DebugConnectionFile.CurrentProtocolVersion,
                        ProcessId = Environment.ProcessId,
                        Url = "https://debug.example.com:8443/",
                        Port = 8443,
                        Token = CliSecretToken,
                        StartedAtUtc = DateTimeOffset.UtcNow,
                    }
                );
                using (var stdout = new StringWriter())
                using (var stderr = new StringWriter())
                {
                    var code = await Program.RunAsync(
                        new[] { "--allow-remote", "--connection-file", connFile, "status" },
                        stdout,
                        stderr
                    );
                    Assert.That(code, Is.EqualTo(2));
                    Assert.That(stderr.ToString(), Does.Not.Contain(CliSecretToken));
                }

                // Explicit remote HTTPS without --allow-remote fails; with --allow-remote resolves; remote HTTP always fails.
                Assert.That(CliOptions.TryParse(_remoteHttpsNoFlagArgs, out var remoteNoFlag, out _), Is.True);
                Assert.That(remoteNoFlag.TryResolveConnection(out _, out _, out var noFlagErr, _ => null), Is.False);
                Assert.That(noFlagErr, Does.Not.Contain(CliSecretToken));

                Assert.That(CliOptions.TryParse(_remoteHttpsWithFlagArgs, out var remoteWithFlag, out _), Is.True);
                Assert.That(
                    remoteWithFlag.TryResolveConnection(out var remoteUri, out var resolvedToken, out _, _ => null),
                    Is.True
                );
                Assert.That(remoteUri.AbsoluteUri, Is.EqualTo("https://debug.example.com:8443/"));
                Assert.That(resolvedToken, Is.EqualTo(CliSecretToken));

                Assert.That(CliOptions.TryParse(_remotePlainHttpArgs, out var remotePlainHttp, out _), Is.True);
                Assert.That(
                    remotePlainHttp.TryResolveConnection(out _, out _, out var plainHttpErr, _ => null),
                    Is.False
                );
                Assert.That(plainHttpErr, Does.Not.Contain(CliSecretToken));
            }
            finally
            {
                if (Directory.Exists(connDir))
                {
                    Directory.Delete(connDir, recursive: true);
                }
            }
        }

        [Test]
        [System.Diagnostics.CodeAnalysis.SuppressMessage(
            "Interoperability",
            "CA1416",
            Justification = "The test explicitly ignores non-Unix platforms before invoking Unix file mode APIs."
        )]
        public void ConnectionFile_UnsafeParentDirectoryAndSymlink_FailClosed()
        {
            if (OperatingSystem.IsWindows())
            {
                Assert.Ignore("Unix directory permission and symlink checks apply only on Unix platforms.");
            }

            var info = new DebugConnectionInfo
            {
                ProtocolVersion = DebugConnectionFile.CurrentProtocolVersion,
                ProcessId = Environment.ProcessId,
                Url = "http://127.0.0.1:18080/",
                Port = 18080,
                Token = "local-token",
                StartedAtUtc = DateTimeOffset.UtcNow,
            };

            // Explicitly create world-writable and group-readable directories rather than assuming /tmp permissions.
            var worldWritableDir = Path.Combine(Path.GetTempPath(), $"unitykits-open-dir-{Guid.NewGuid():N}");
            var groupReadableDir = Path.Combine(Path.GetTempPath(), $"unitykits-group-dir-{Guid.NewGuid():N}");
            var privateDir = Path.Combine(Path.GetTempPath(), $"unitykits-private-dir-{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(worldWritableDir);
                File.SetUnixFileMode(
                    worldWritableDir,
                    UnixFileMode.UserRead
                        | UnixFileMode.UserWrite
                        | UnixFileMode.UserExecute
                        | UnixFileMode.GroupRead
                        | UnixFileMode.GroupWrite
                        | UnixFileMode.GroupExecute
                        | UnixFileMode.OtherRead
                        | UnixFileMode.OtherWrite
                        | UnixFileMode.OtherExecute
                );

                var worldWritableFile = Path.Combine(worldWritableDir, DebugConnectionFile.DefaultFileName);
                Assert.Throws<UnauthorizedAccessException>(() => DebugConnectionFile.Write(worldWritableFile, info));
                Assert.That(File.Exists(worldWritableFile), Is.False);

                Directory.CreateDirectory(groupReadableDir);
                File.SetUnixFileMode(
                    groupReadableDir,
                    UnixFileMode.UserRead
                        | UnixFileMode.UserWrite
                        | UnixFileMode.UserExecute
                        | UnixFileMode.GroupRead
                        | UnixFileMode.GroupExecute
                );

                var groupReadableFile = Path.Combine(groupReadableDir, DebugConnectionFile.DefaultFileName);
                Assert.Throws<UnauthorizedAccessException>(() => DebugConnectionFile.Write(groupReadableFile, info));
                Assert.That(File.Exists(groupReadableFile), Is.False);

                // A private 0700 directory must succeed for regular files while rejecting symlinks.
                Directory.CreateDirectory(
                    privateDir,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                );
                var realFile = Path.Combine(privateDir, "real.json");
                DebugConnectionFile.Write(realFile, info);
                var loaded = DebugConnectionFile.Read(realFile);
                Assert.That(loaded.Token, Is.EqualTo(info.Token));

                var linkFile = Path.Combine(privateDir, "link.json");
                File.CreateSymbolicLink(linkFile, realFile);

                Assert.Throws<UnauthorizedAccessException>(() => DebugConnectionFile.Write(linkFile, info));
                Assert.Throws<UnauthorizedAccessException>(() => DebugConnectionFile.Read(linkFile));
            }
            finally
            {
                if (Directory.Exists(worldWritableDir))
                {
                    Directory.Delete(worldWritableDir, recursive: true);
                }

                if (Directory.Exists(groupReadableDir))
                {
                    Directory.Delete(groupReadableDir, recursive: true);
                }

                if (Directory.Exists(privateDir))
                {
                    Directory.Delete(privateDir, recursive: true);
                }
            }
        }

        [Test]
        public void RemoteBindValidation_RejectsPlaintextHttpWeakTokenPortZeroMissingLimitAndConnectionFile()
        {
            const string strongHexToken = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
            const string weakToken = "weak-secret-token";
            using var host = SignalHost.Create().Build();

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                DebugHttpServer.Create(host).WithAuthFailureLimit(0, TimeSpan.FromSeconds(10))
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                DebugHttpServer.Create(host).WithAuthFailureLimit(3, TimeSpan.Zero)
            );

            // Plaintext HTTP on non-loopback is completely forbidden even with all flags set.
            Assert.Throws<ArgumentException>(() =>
                DebugHttpServer
                    .Create(host)
                    .WithBindAddress("http://192.168.1.10:8080/")
                    .WithAllowNonLoopback(true)
                    .WithBearerToken(strongHexToken)
                    .WithAuthFailureLimit(5, TimeSpan.FromSeconds(30))
                    .Build()
            );

            // Non-loopback HTTPS with weak token must fail before start and never expose token.
            var weakEx = Assert.Throws<ArgumentException>(() =>
                DebugHttpServer
                    .Create(host)
                    .WithBindAddress("https://192.168.1.10:8443/")
                    .WithAllowNonLoopback(true)
                    .WithBearerToken(weakToken)
                    .WithAuthFailureLimit(5, TimeSpan.FromSeconds(30))
                    .Build()
            );
            Assert.That(weakEx!.Message, Does.Not.Contain(weakToken));

            // Degenerate 64-char repeated hex token must also be rejected.
            Assert.Throws<ArgumentException>(() =>
                DebugHttpServer
                    .Create(host)
                    .WithBindAddress("https://192.168.1.10:8443/")
                    .WithAllowNonLoopback(true)
                    .WithBearerToken(new string('a', 64))
                    .WithAuthFailureLimit(5, TimeSpan.FromSeconds(30))
                    .Build()
            );

            // Non-loopback HTTPS with ephemeral port 0 must fail.
            Assert.Throws<ArgumentException>(() =>
                DebugHttpServer
                    .Create(host)
                    .WithBindAddress("https://192.168.1.10:0/")
                    .WithAllowNonLoopback(true)
                    .WithBearerToken(strongHexToken)
                    .WithAuthFailureLimit(5, TimeSpan.FromSeconds(30))
                    .Build()
            );

            // Non-loopback HTTPS without WithAuthFailureLimit must fail.
            Assert.Throws<ArgumentException>(() =>
                DebugHttpServer
                    .Create(host)
                    .WithBindAddress("https://192.168.1.10:8443/")
                    .WithAllowNonLoopback(true)
                    .WithBearerToken(strongHexToken)
                    .Build()
            );

            // Non-loopback HTTPS with connection file must fail (connection files are local-only).
            var connDir = Path.Combine(Path.GetTempPath(), $"unitykits-remote-conn-{Guid.NewGuid():N}");
            var connFile = Path.Combine(connDir, DebugConnectionFile.DefaultFileName);
            Assert.Throws<ArgumentException>(() =>
                DebugHttpServer
                    .Create(host)
                    .WithBindAddress("https://192.168.1.10:8443/")
                    .WithAllowNonLoopback(true)
                    .WithBearerToken(strongHexToken)
                    .WithAuthFailureLimit(5, TimeSpan.FromSeconds(30))
                    .WithConnectionFile(connFile)
                    .Build()
            );
            Assert.That(File.Exists(connFile), Is.False);
        }

        [Test]
        public async Task AuthFailureLimit_Returns429BeforeBodyReadAndRecoversAfterWindow()
        {
            using var host = SignalHost.Create().Build();
            using var server = DebugHttpServer
                .Create(host)
                .WithAutoDispatch()
                .WithMaxRequestBodyBytes(64)
                .WithAuthFailureLimit(2, TimeSpan.FromMilliseconds(250))
                .Build()
                .Start();

            using var badClient = new HttpClient { BaseAddress = server.Endpoint };
            badClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");

            var fail1 = await badClient.GetAsync("/v1/health");
            Assert.That(fail1.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            var fail2 = await badClient.GetAsync("/v1/health");
            Assert.That(fail2.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            // Exceeding the limit must return 429 before reading an oversized body (not 413).
            using var oversizedContent = new StringContent(
                "{\"padding\":\"" + new string('x', 256) + "\"}",
                Encoding.UTF8,
                "application/json"
            );
            var throttled = await badClient.PostAsync("/v1/commands", oversizedContent);
            Assert.That((int)throttled.StatusCode, Is.EqualTo(429));

            // Wait for the monotonic window to elapse, then verify a valid request succeeds.
            await Task.Delay(320);
            using var goodClient = CreateAuthorizedClient(server);
            var recovered = await goodClient.GetAsync("/v1/health");
            Assert.That(recovered.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        [Test]
        public async Task AuthFailureLimit_ConcurrentBurstAtBoundary_ReturnsExact401And429Counts()
        {
            var timeout = TimeSpan.FromSeconds(5);
            using var host = SignalHost.Create().Build();
            using var server = DebugHttpServer
                .Create(host)
                .WithAutoDispatch()
                .WithAuthFailureLimit(2, TimeSpan.FromSeconds(30))
                .Build()
                .Start();

            using var badClient = new HttpClient { BaseAddress = server.Endpoint };
            badClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");

            var startGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var requests = new Task<HttpResponseMessage>[5];
            for (var i = 0; i < requests.Length; i++)
            {
                requests[i] = Task.Run(async () =>
                {
                    await startGate.Task.WaitAsync(timeout).ConfigureAwait(false);
                    return await badClient.GetAsync("/v1/health").ConfigureAwait(false);
                });
            }

            startGate.TrySetResult(true);
            var responses = await Task.WhenAll(requests).WaitAsync(timeout);

            var unauthorizedCount = 0;
            var throttledCount = 0;
            foreach (var response in responses)
            {
                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    unauthorizedCount++;
                }
                else if ((int)response.StatusCode == 429)
                {
                    throttledCount++;
                }

                response.Dispose();
            }

            Assert.That(unauthorizedCount, Is.EqualTo(2));
            Assert.That(throttledCount, Is.EqualTo(3));

            using var goodClient = CreateAuthorizedClient(server);
            using var blockedGood = await goodClient.GetAsync("/v1/health").WaitAsync(timeout);
            Assert.That((int)blockedGood.StatusCode, Is.EqualTo(429));
        }

        [Test]
        public void RemoteClientEndpointValidation_RequiresAllowRemoteAndHttpsForNonLoopback()
        {
            var loopbackHttp = DebugHttpClient.ValidateEndpoint(new Uri("http://127.0.0.1:18080/"), allowRemote: false);
            Assert.That(loopbackHttp.Host, Is.EqualTo("127.0.0.1"));

            Assert.Throws<ArgumentException>(() =>
                DebugHttpClient.ValidateEndpoint(new Uri("http://192.168.1.10:8080/"), allowRemote: false)
            );
            Assert.Throws<ArgumentException>(() =>
                DebugHttpClient.ValidateEndpoint(new Uri("http://192.168.1.10:8080/"), allowRemote: true)
            );
            Assert.Throws<ArgumentException>(() =>
                DebugHttpClient.ValidateEndpoint(new Uri("https://192.168.1.10:8443/"), allowRemote: false)
            );

            var allowedRemoteHttps = DebugHttpClient.ValidateEndpoint(
                new Uri("https://192.168.1.10:8443/"),
                allowRemote: true
            );
            Assert.That(allowedRemoteHttps.Scheme, Is.EqualTo(Uri.UriSchemeHttps));
        }
    }
}
