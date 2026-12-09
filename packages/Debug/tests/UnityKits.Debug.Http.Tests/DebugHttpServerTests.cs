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
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Http.Tests
{
    public sealed class DebugHttpServerTests
    {
        private sealed class DelegateSection : IDebugSection
        {
            private readonly Func<JsonElement> _capture;

            public DelegateSection(string name, Func<JsonElement> capture)
            {
                Name = name;
                _capture = capture;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() => _capture();
        }

        private static HttpClient CreateAuthorizedClient(DebugHttpServer server)
        {
            var client = new HttpClient { BaseAddress = server.Endpoint };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", server.Token);
            return client;
        }

        [Test]
        public async Task AutoDispatch_ServesStatusSnapshotSectionsAndControlsOverHttp()
        {
            var hub = new DebugHub();
            var paused = false;
            var scale = 1.0;
            var invokedCount = 0;

            using var reg = hub.Register(
                new DelegateSection("time", () => JsonSerializer.SerializeToElement(new { paused, scale })),
                new DebugButton("time.step", () => invokedCount++),
                new DebugToggle("time.paused", () => paused, v => paused = v),
                new DebugSlider("time.scale", 0, 4, () => scale, v => scale = v, step: 0.5)
            );

            using var server = DebugHttpServer.Create(hub).WithAutoDispatch().Build().Start();
            using var client = CreateAuthorizedClient(server);

            // Status
            var statusResp = await client.GetAsync(DebugHttpRoutes.Health);
            Assert.That(statusResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await statusResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("protocolVersion").GetInt32(), Is.EqualTo(1));
                Assert.That(doc.RootElement.GetProperty("hasDebugHub").GetBoolean(), Is.True);
                Assert.That(doc.RootElement.GetProperty("hasSignalHost").GetBoolean(), Is.False);
                Assert.That(doc.RootElement.GetProperty("sectionCount").GetInt32(), Is.EqualTo(1));
                Assert.That(doc.RootElement.GetProperty("controlCount").GetInt32(), Is.EqualTo(3));
            }

            // Snapshot
            var snapResp = await client.GetAsync(DebugHttpRoutes.DebugSnapshot);
            Assert.That(snapResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await snapResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("sections").GetArrayLength(), Is.EqualTo(1));
                Assert.That(doc.RootElement.GetProperty("controls").GetArrayLength(), Is.EqualTo(3));
            }

            // Invoke control
            var invokeResp = await client.PostAsync(
                DebugHttpRoutes.DebugControlInvoke("time.step"),
                new StringContent(string.Empty)
            );
            Assert.That(invokeResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(invokedCount, Is.EqualTo(1));

            // Set value (slider + toggle)
            var setScaleResp = await client.PostAsync(
                DebugHttpRoutes.DebugControlValue("time.scale"),
                new StringContent("{\"value\":2.5}", Encoding.UTF8, "application/json")
            );
            Assert.That(setScaleResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(scale, Is.EqualTo(2.5));

            var setPausedResp = await client.PostAsync(
                DebugHttpRoutes.DebugControlValue("time.paused"),
                new StringContent("{\"value\":true}", Encoding.UTF8, "application/json")
            );
            Assert.That(setPausedResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(paused, Is.True);

            // Verify section reflects updated state
            var sectionResp = await client.GetAsync(DebugHttpRoutes.DebugSectionByName("time"));
            Assert.That(sectionResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await sectionResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("data").GetProperty("paused").GetBoolean(), Is.True);
                Assert.That(doc.RootElement.GetProperty("data").GetProperty("scale").GetDouble(), Is.EqualTo(2.5));
            }

            // Invalid value -> 400
            var invalidResp = await client.PostAsync(
                DebugHttpRoutes.DebugControlValue("time.scale"),
                new StringContent("{\"value\":999}", Encoding.UTF8, "application/json")
            );
            Assert.That(invalidResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            // Not found -> 404
            var missingSectionResp = await client.GetAsync(DebugHttpRoutes.DebugSectionByName("does-not-exist"));
            Assert.That(missingSectionResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            var missingControlResp = await client.PostAsync(
                DebugHttpRoutes.DebugControlInvoke("missing"),
                new StringContent(string.Empty)
            );
            Assert.That(missingControlResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            // Signal endpoint on DebugHub-only server -> 501
            var signalResp = await client.GetAsync(DebugHttpRoutes.SignalNodes);
            Assert.That(signalResp.StatusCode, Is.EqualTo(HttpStatusCode.NotImplemented));
        }

        [Test]
        public async Task UnifiedServer_HostsBothDebugHubAndSignalHost_AndCliDebugCommandsWork()
        {
            var hub = new DebugHub();
            using var signals = SignalHost.Create().Build();

            var paused = false;
            var invoked = 0;
            using var hubReg = hub.Scope()
                .AddSection("game", () => new { paused, invoked })
                .AddButton("game.step", () => invoked++)
                .AddToggle("game.paused", () => paused, v => paused = v)
                .Build();
            using var sigReg = signals.RegisterButton("ui.ok", () => { }, "OK");
            using var binding = hub.BindSignalHost(signals);

            using var server = DebugHttpServer.Create(hub, signals).WithAutoDispatch().Build().Start();
            using var client = CreateAuthorizedClient(server);

            var statusResp = await client.GetAsync(DebugHttpRoutes.Health);
            Assert.That(statusResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await statusResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("hasDebugHub").GetBoolean(), Is.True);
                Assert.That(doc.RootElement.GetProperty("hasSignalHost").GetBoolean(), Is.True);
                Assert.That(doc.RootElement.GetProperty("sectionCount").GetInt32(), Is.EqualTo(2));
                Assert.That(doc.RootElement.GetProperty("controlCount").GetInt32(), Is.EqualTo(2));
                Assert.That(doc.RootElement.GetProperty("nodeCount").GetInt32(), Is.EqualTo(1));
            }

            async Task<(int Code, string Out, string Err)> RunCli(params string[] args)
            {
                using var stdout = new StringWriter();
                using var stderr = new StringWriter();
                var cli = new DebugCli(stdout, stderr);
                var fullArgs = new string[args.Length + 4];
                fullArgs[0] = "--url";
                fullArgs[1] = server.Endpoint.ToString();
                fullArgs[2] = "--token";
                fullArgs[3] = server.Token;
                Array.Copy(args, 0, fullArgs, 4, args.Length);
                var code = await cli.RunAsync(fullArgs);
                return (code, stdout.ToString().Trim(), stderr.ToString().Trim());
            }

            var sections = await RunCli("debug", "sections");
            Assert.That(sections.Code, Is.EqualTo(0), sections.Err);
            Assert.That(sections.Out, Does.Contain("game"));
            Assert.That(sections.Out, Does.Contain("signals"));

            var controls = await RunCli("debug", "controls");
            Assert.That(controls.Code, Is.EqualTo(0), controls.Err);
            Assert.That(controls.Out, Does.Contain("game.step"));

            var invoke = await RunCli("debug", "invoke", "game.step");
            Assert.That(invoke.Code, Is.EqualTo(0), invoke.Err);
            Assert.That(invoked, Is.EqualTo(1));

            var set = await RunCli("debug", "set", "game.paused", "true");
            Assert.That(set.Code, Is.EqualTo(0), set.Err);
            Assert.That(paused, Is.True);

            var sec = await RunCli("debug", "section", "game");
            Assert.That(sec.Code, Is.EqualTo(0), sec.Err);
            Assert.That(sec.Out, Does.Contain("\"paused\":true"));

            var snap = await RunCli("debug", "snapshot", "--section", "signals");
            Assert.That(snap.Code, Is.EqualTo(0), snap.Err);
            Assert.That(snap.Out, Does.Contain("\"nodeCount\":1"));
        }

        [Test]
        public async Task SignalOnlyServer_Returns501ForDebugEndpoints()
        {
            using var signals = SignalHost.Create().Build();
            using var server = DebugHttpServer.Create(signals).WithAutoDispatch().Build().Start();
            using var client = CreateAuthorizedClient(server);

            var debugSnap = await client.GetAsync(DebugHttpRoutes.DebugSnapshot);
            Assert.That(debugSnap.StatusCode, Is.EqualTo(HttpStatusCode.NotImplemented));
        }

        [Test]
        public async Task PumpMode_ExecutesRequestsOnCallerThread()
        {
            var hub = new DebugHub();
            var observedThreadId = -1;
            var pumpThreadId = -1;

            using var reg = hub.RegisterSection(new DelegateSection("thread", () =>
                {
                    observedThreadId = Environment.CurrentManagedThreadId;
                    return JsonSerializer.SerializeToElement(new { threadId = observedThreadId });
                }));

            using var server = DebugHttpServer.Create(hub).WithAutoDispatch(false).Build().Start();
            using var client = CreateAuthorizedClient(server);
            using var stopPump = new CancellationTokenSource(TimeSpan.FromSeconds(5));

            var pumpThread = new Thread(() =>
            {
                pumpThreadId = Environment.CurrentManagedThreadId;
                while (!stopPump.IsCancellationRequested)
                {
                    if (server.ProcessPendingRequests() == 0)
                        Thread.Sleep(2);
                }
            })
            {
                IsBackground = true,
            };
            pumpThread.Start();

            try
            {
                var response = await client.GetAsync(DebugHttpRoutes.DebugSectionByName("thread"));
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
            var hub = new DebugHub();
            using var server = DebugHttpServer
                .Create(hub)
                .WithAutoDispatch()
                .WithBearerToken("secret-token-123")
                .Build()
                .Start();
            using var client = new HttpClient { BaseAddress = server.Endpoint };

            var noAuth = await client.GetAsync(DebugHttpRoutes.Health);
            Assert.That(noAuth.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(noAuth.Headers.WwwAuthenticate.ToString(), Does.Contain("Bearer"));

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");
            var wrongAuth = await client.GetAsync(DebugHttpRoutes.Health);
            Assert.That(wrongAuth.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "secret-token-123");
            var okAuth = await client.GetAsync(DebugHttpRoutes.Health);
            Assert.That(okAuth.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        [Test]
        public async Task Endpoints_SectionsControlsSnapshotQueryAndUtf8Body_WorkAsExpected()
        {
            var hub = new DebugHub();
            var name = "初期";
            var invoked = 0;
            using var reg = hub.Scope()
                .AddSection("player", () => new { name })
                .AddSection("audio", () => new { volume = 0.5 })
                .AddInput("player.name", () => name, v => name = v)
                .AddButton("group/action", () => invoked++)
                .Build();

            using var server = DebugHttpServer.Create(hub).WithAutoDispatch().Build().Start();
            using var client = CreateAuthorizedClient(server);

            // GET /v1/debug/sections
            var sectionsResp = await client.GetAsync(DebugHttpRoutes.DebugSections);
            Assert.That(sectionsResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await sectionsResp.Content.ReadAsStringAsync()))
            {
                var arr = doc.RootElement.GetProperty("sections");
                Assert.That(arr.GetArrayLength(), Is.EqualTo(2));
                Assert.That(arr[0].GetString(), Is.EqualTo("audio"));
                Assert.That(arr[1].GetString(), Is.EqualTo("player"));
            }

            // GET /v1/debug/controls
            var controlsResp = await client.GetAsync(DebugHttpRoutes.DebugControls);
            Assert.That(controlsResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await controlsResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("controls").GetArrayLength(), Is.EqualTo(2));
            }

            // GET /v1/debug/snapshot?section=audio and missing
            var singleSnap = await client.GetAsync("/v1/debug/snapshot?section=audio");
            Assert.That(singleSnap.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await singleSnap.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("name").GetString(), Is.EqualTo("audio"));
            }

            var missingSnap = await client.GetAsync("/v1/debug/snapshot?section=unknown");
            Assert.That(missingSnap.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            // POST UTF-8 Japanese JSON without explicit charset in Content-Type
            using var rawContent = new ByteArrayContent(Encoding.UTF8.GetBytes("{\"value\":\"勇者\"}"));
            rawContent.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            var setJpResp = await client.PostAsync(DebugHttpRoutes.DebugControlValue("player.name"), rawContent);
            Assert.That(setJpResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(name, Is.EqualTo("勇者"));

            // Slash in control ID
            var slashResp = await client.PostAsync(
                "/v1/debug/controls/group/action/invoke",
                new StringContent(string.Empty)
            );
            Assert.That(slashResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(invoked, Is.EqualTo(1));
        }

        [Test]
        public async Task SecurityAndErrorResponses_OriginHostMethodNotAllowedAndStatusMapping()
        {
            var hub = new DebugHub();
            using var reg = hub.Scope()
                .AddButton("disabled", () => { }, isInteractable: () => false)
                .AddButton("broken", () => throw new InvalidOperationException("boom"))
                .Build();

            using var server = DebugHttpServer
                .Create(hub)
                .WithAutoDispatch()
                .WithBearerToken("top-secret")
                .WithMaxRequestBodyBytes(32)
                .Build()
                .Start();
            using var client = CreateAuthorizedClient(server);

            // Origin header -> 403
            using (var originReq = new HttpRequestMessage(HttpMethod.Get, DebugHttpRoutes.Health))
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
            var wrongMethod = await client.PostAsync(DebugHttpRoutes.Health, new StringContent(string.Empty));
            Assert.That(wrongMethod.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            Assert.That(wrongMethod.Content.Headers.Allow, Contains.Item("GET"));

            // 413 Payload Too Large
            var tooLarge = await client.PostAsync(
                DebugHttpRoutes.DebugControlValue("disabled"),
                new StringContent("{\"value\":\"" + new string('a', 64) + "\"}", Encoding.UTF8, "application/json")
            );
            Assert.That(tooLarge.StatusCode, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));

            // 409 NotInteractable
            var notInteractable = await client.PostAsync(
                DebugHttpRoutes.DebugControlInvoke("disabled"),
                new StringContent(string.Empty)
            );
            Assert.That(notInteractable.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            // 500 OperationFailed
            var opFailed = await client.PostAsync(
                DebugHttpRoutes.DebugControlInvoke("broken"),
                new StringContent(string.Empty)
            );
            Assert.That(opFailed.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));

            // 404 Unknown Route
            var unknownRoute = await client.GetAsync("/no-such-route");
            Assert.That(unknownRoute.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }

        [Test]
        public async Task PumpMode_TimeoutAndDisposeAsync_Return504AndStopCleanly()
        {
            var hub = new DebugHub();
            await using var server = DebugHttpServer
                .Create(hub)
                .WithAutoDispatch(false)
                .WithRequestTimeout(TimeSpan.FromMilliseconds(150))
                .Build()
                .Start();
            using var client = CreateAuthorizedClient(server);

            var resp = await client.GetAsync(DebugHttpRoutes.Health);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.GatewayTimeout));
        }

        [Test]
        public void Builder_ValidationChecks()
        {
            var hub = new DebugHub();
            using var signals = SignalHost.Create().Build();
            Assert.Throws<ArgumentNullException>(() => DebugHttpServer.Create((DebugHub)null!));
            Assert.Throws<ArgumentNullException>(() => DebugHttpServer.Create((SignalHost)null!));
            Assert.Throws<ArgumentNullException>(() => DebugHttpServer.Create((DebugHub)null!, signals));
            Assert.Throws<ArgumentNullException>(() => DebugHttpServer.Create(hub, (SignalHost)null!));
            Assert.Throws<ArgumentException>(() => DebugHttpServer.Create(hub).WithBindAddress("   "));
            Assert.Throws<ArgumentOutOfRangeException>(() => DebugHttpServer.Create(hub).WithMaxQueuedRequests(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => DebugHttpServer.Create(hub).WithMaxRequestBodyBytes(0));
            Assert.Throws<ArgumentException>(() =>
                DebugHttpServer.Create(hub).WithBindAddress("http://0.0.0.0:12345/").Build()
            );
        }

        [Test]
        public async Task MethodNotAllowed_Returns405WithAllowHeader_ForGetAndPostRoutes()
        {
            var hub = new DebugHub();
            using var signals = SignalHost.Create().Build();
            using var server = DebugHttpServer.Create(hub, signals).WithAutoDispatch().Build().Start();
            using var client = CreateAuthorizedClient(server);

            var postHealth = await client.PostAsync(DebugHttpRoutes.Health, new StringContent(string.Empty));
            Assert.That(postHealth.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            Assert.That(postHealth.Content.Headers.Allow, Contains.Item("GET"));

            var getCommands = await client.GetAsync(DebugHttpRoutes.SignalCommands);
            Assert.That(getCommands.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            Assert.That(getCommands.Content.Headers.Allow, Contains.Item("POST"));

            var getControlInvoke = await client.GetAsync(DebugHttpRoutes.DebugControlInvoke("any"));
            Assert.That(getControlInvoke.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            Assert.That(getControlInvoke.Content.Headers.Allow, Contains.Item("POST"));

            var getCancel = await client.GetAsync(DebugHttpRoutes.CancelSignalCommandById("cmd-1"));
            Assert.That(getCancel.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            Assert.That(getCancel.Content.Headers.Allow, Contains.Item("POST"));
        }

        [Test]
        public async Task AutoDispatch_UnhandledExceptionReturns500Json_AndTimeoutReturns504()
        {
            var hub = new DebugHub();
            using var signals = SignalHost.Create().WithImmediateExecution(false).Build();
            var shouldThrow = false;
            using var boomReg = signals.RegisterToggle(
                "val.boom",
                () => shouldThrow ? throw new InvalidOperationException("getter exploded") : false,
                _ => { },
                "Boom"
            );
            shouldThrow = true;
            using var btnReg = signals.RegisterButton("btn.slow", () => { }, "Slow");

            using var server = DebugHttpServer
                .Create(hub, signals)
                .WithAutoDispatch()
                .WithRequestTimeout(TimeSpan.FromMilliseconds(120))
                .Build()
                .Start();
            using var client = CreateAuthorizedClient(server);

            var errorResp = await client.GetAsync(DebugHttpRoutes.SignalNodeById("val.boom"));
            Assert.That(errorResp.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
            var errorBody = await errorResp.Content.ReadAsStringAsync();
            Assert.That(errorBody, Does.Contain("InternalError"));
            Assert.That(errorBody, Does.Contain("getter exploded"));

            // SignalHost.ProcessPending is never called, so waitForCompletion times out with 504.
            var timeoutResp = await client.PostAsync(
                DebugHttpRoutes.SignalCommands,
                new StringContent(
                    "{\"nodeId\":\"btn.slow\",\"action\":\"invoke\",\"waitForCompletion\":true}",
                    Encoding.UTF8,
                    "application/json"
                )
            );
            Assert.That(timeoutResp.StatusCode, Is.EqualTo(HttpStatusCode.GatewayTimeout));
            var timeoutBody = await timeoutResp.Content.ReadAsStringAsync();
            Assert.That(timeoutBody, Does.Contain("RequestTimeout"));
        }

        [Test]
        public async Task SignalNodes_OutOfRangeNumericKind_Returns400()
        {
            using var signals = SignalHost.Create().Build();
            using var server = DebugHttpServer.Create(signals).WithAutoDispatch().Build().Start();
            using var client = CreateAuthorizedClient(server);

            var resp = await client.GetAsync(DebugHttpRoutes.SignalNodes + "?kind=999");
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var body = await resp.Content.ReadAsStringAsync();
            Assert.That(body, Does.Contain("InvalidQuery"));
        }
    }
}
