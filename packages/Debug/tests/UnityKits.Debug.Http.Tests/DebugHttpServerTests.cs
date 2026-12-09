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
using UnityKits.Debug.Http;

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

        [Test]
        public async Task AutoDispatch_ServesHealthSnapshotSectionsAndControlsOverHttp()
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

            using var server = DebugHttpServer.Start(hub, new DebugHttpOptions { AutoDispatch = true });
            using var client = new HttpClient { BaseAddress = server.BaseUri };

            // Health
            var healthResp = await client.GetAsync("/health");
            Assert.That(healthResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await healthResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("ok"));
                Assert.That(doc.RootElement.GetProperty("sectionCount").GetInt32(), Is.EqualTo(1));
                Assert.That(doc.RootElement.GetProperty("controlCount").GetInt32(), Is.EqualTo(3));
            }

            // Snapshot
            var snapResp = await client.GetAsync("/snapshot");
            Assert.That(snapResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await snapResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("sections").GetArrayLength(), Is.EqualTo(1));
                Assert.That(doc.RootElement.GetProperty("controls").GetArrayLength(), Is.EqualTo(3));
            }

            // Invoke control
            var invokeResp = await client.PostAsync("/controls/time.step/invoke", new StringContent(string.Empty));
            Assert.That(invokeResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(invokedCount, Is.EqualTo(1));

            // Set value (slider + toggle)
            var setScaleResp = await client.PostAsync(
                "/controls/time.scale/value",
                new StringContent("{\"value\":2.5}", Encoding.UTF8, "application/json")
            );
            Assert.That(setScaleResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(scale, Is.EqualTo(2.5));

            var setPausedResp = await client.PostAsync(
                "/controls/time.paused/value",
                new StringContent("{\"value\":true}", Encoding.UTF8, "application/json")
            );
            Assert.That(setPausedResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(paused, Is.True);

            // Verify section reflects updated state
            var sectionResp = await client.GetAsync("/sections/time");
            Assert.That(sectionResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await sectionResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("data").GetProperty("paused").GetBoolean(), Is.True);
                Assert.That(doc.RootElement.GetProperty("data").GetProperty("scale").GetDouble(), Is.EqualTo(2.5));
            }

            // Invalid value -> 400
            var invalidResp = await client.PostAsync(
                "/controls/time.scale/value",
                new StringContent("{\"value\":999}", Encoding.UTF8, "application/json")
            );
            Assert.That(invalidResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            // Not found -> 404
            var missingSectionResp = await client.GetAsync("/sections/does-not-exist");
            Assert.That(missingSectionResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            var missingControlResp = await client.PostAsync(
                "/controls/missing/invoke",
                new StringContent(string.Empty)
            );
            Assert.That(missingControlResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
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

            using var server = DebugHttpServer.Start(hub, new DebugHttpOptions { AutoDispatch = false });
            using var client = new HttpClient { BaseAddress = server.BaseUri };
            using var stopPump = new CancellationTokenSource(TimeSpan.FromSeconds(5));

            var pumpThread = new Thread(() =>
            {
                pumpThreadId = Environment.CurrentManagedThreadId;
                while (!stopPump.IsCancellationRequested)
                {
                    if (server.Pump() == 0)
                        Thread.Sleep(2);
                }
            })
            {
                IsBackground = true,
            };
            pumpThread.Start();

            try
            {
                var response = await client.GetAsync("/sections/thread");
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
            using var server = DebugHttpServer.Start(
                hub,
                new DebugHttpOptions { AutoDispatch = true, BearerToken = "secret-token-123" }
            );
            using var client = new HttpClient { BaseAddress = server.BaseUri };

            var noAuth = await client.GetAsync("/health");
            Assert.That(noAuth.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");
            var wrongAuth = await client.GetAsync("/health");
            Assert.That(wrongAuth.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "secret-token-123");
            var okAuth = await client.GetAsync("/health");
            Assert.That(okAuth.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        [Test]
        public async Task FluentStart_AndDisposeAsync_ServesRequestsAndStopsCleanly()
        {
            var hub = new DebugHub();
            using var reg = hub.Scope().AddSection("status", () => new { ready = true }).Build();

            await using var server = DebugHttpServer.Start(hub, options =>
                options
                    .WithHost(DebugHttpOptions.DefaultHost)
                    .WithPort(0)
                    .WithAutoDispatch()
                    .WithMaxRequestBodyBytes(32 * 1024)
                    .WithRequestTimeout(TimeSpan.FromSeconds(5))
            );

            using var client = new HttpClient { BaseAddress = server.BaseUri };
            var response = await client.GetAsync("/sections/status");
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var body = await response.Content.ReadAsStringAsync();
            Assert.That(body, Does.Contain("\"ready\":true"));

            await server.StopAsync();
            Assert.That(server.IsRunning, Is.False);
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

            using var server = DebugHttpServer.Start(hub, new DebugHttpOptions { AutoDispatch = true });
            using var client = new HttpClient { BaseAddress = server.BaseUri };

            // GET /sections
            var sectionsResp = await client.GetAsync("/sections");
            Assert.That(sectionsResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await sectionsResp.Content.ReadAsStringAsync()))
            {
                var arr = doc.RootElement.GetProperty("sections");
                Assert.That(arr.GetArrayLength(), Is.EqualTo(2));
                Assert.That(arr[0].GetString(), Is.EqualTo("audio"));
                Assert.That(arr[1].GetString(), Is.EqualTo("player"));
            }

            // GET /controls
            var controlsResp = await client.GetAsync("/controls");
            Assert.That(controlsResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await controlsResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("controls").GetArrayLength(), Is.EqualTo(2));
            }

            // GET /snapshot?section=audio and missing
            var singleSnap = await client.GetAsync("/snapshot?section=audio");
            Assert.That(singleSnap.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await singleSnap.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("name").GetString(), Is.EqualTo("audio"));
            }

            var missingSnap = await client.GetAsync("/snapshot?section=unknown");
            Assert.That(missingSnap.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            // POST UTF-8 Japanese JSON without explicit charset in Content-Type
            using var rawContent = new ByteArrayContent(Encoding.UTF8.GetBytes("{\"value\":\"勇者\"}"));
            rawContent.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            var setJpResp = await client.PostAsync("/controls/player.name/value", rawContent);
            Assert.That(setJpResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(name, Is.EqualTo("勇者"));

            // Slash in control ID
            var slashResp = await client.PostAsync("/controls/group/action/invoke", new StringContent(string.Empty));
            Assert.That(slashResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(invoked, Is.EqualTo(1));
        }

        [Test]
        public async Task ErrorResponses_MethodNotAllowedPayloadTooLargeInvalidBodyAndStatusMapping()
        {
            var hub = new DebugHub();
            using var reg = hub.Scope()
                .AddButton("disabled", () => { }, isInteractable: () => false)
                .AddButton("broken", () => throw new InvalidOperationException("boom"))
                .Build();

            using var server = DebugHttpServer.Start(
                hub,
                new DebugHttpOptions { AutoDispatch = true, MaxRequestBodyBytes = 32 }
            );
            using var client = new HttpClient { BaseAddress = server.BaseUri };

            // 405 Method Not Allowed
            var wrongMethod = await client.PostAsync("/health", new StringContent(string.Empty));
            Assert.That(wrongMethod.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));

            // 413 Payload Too Large
            var tooLarge = await client.PostAsync(
                "/controls/disabled/value",
                new StringContent("{\"value\":\"" + new string('a', 64) + "\"}", Encoding.UTF8, "application/json")
            );
            Assert.That(tooLarge.StatusCode, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));

            // 400 Invalid Body (empty, missing value, malformed json)
            var emptyBody = await client.PostAsync(
                "/controls/disabled/value",
                new StringContent(string.Empty, Encoding.UTF8, "application/json")
            );
            Assert.That(emptyBody.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            var missingProp = await client.PostAsync(
                "/controls/disabled/value",
                new StringContent("{\"other\":1}", Encoding.UTF8, "application/json")
            );
            Assert.That(missingProp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            var badJson = await client.PostAsync(
                "/controls/disabled/value",
                new StringContent("{broken", Encoding.UTF8, "application/json")
            );
            Assert.That(badJson.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            // 409 NotInteractable
            var notInteractable = await client.PostAsync("/controls/disabled/invoke", new StringContent(string.Empty));
            Assert.That(notInteractable.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            // 500 OperationFailed
            var opFailed = await client.PostAsync("/controls/broken/invoke", new StringContent(string.Empty));
            Assert.That(opFailed.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));

            // 404 Unknown Route
            var unknownRoute = await client.GetAsync("/no-such-route");
            Assert.That(unknownRoute.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }

        [Test]
        public async Task SetValueOverHttp_ControlExecutedEventValueSurvivesAfterResponse()
        {
            var hub = new DebugHub();
            var name = "before";
            using var reg = hub.Scope().AddInput("player.name", () => name, v => name = v).Build();

            DebugControlExecution? captured = null;
            hub.ControlExecuted += e => captured = e;

            using var server = DebugHttpServer.Start(hub, new DebugHttpOptions { AutoDispatch = true });
            using var client = new HttpClient { BaseAddress = server.BaseUri };

            var resp = await client.PostAsync(
                "/controls/player.name/value",
                new StringContent("{\"value\":\"after\"}", Encoding.UTF8, "application/json")
            );
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(captured.HasValue, Is.True);
            Assert.That(captured!.Value.Value.HasValue, Is.True);
            Assert.That(captured.Value.Value!.Value.GetString(), Is.EqualTo("after"));
        }

        [Test]
        public async Task PumpMode_TimeoutAndShutdown_Returns504And503()
        {
            var hub = new DebugHub();

            using (
                var timeoutServer = DebugHttpServer.Start(
                    hub,
                    new DebugHttpOptions { AutoDispatch = false, RequestTimeout = TimeSpan.FromMilliseconds(150) }
                )
            )
            {
                using var client = new HttpClient { BaseAddress = timeoutServer.BaseUri };
                var resp = await client.GetAsync("/health");
                Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.GatewayTimeout));
            }

            var shutdownServer = DebugHttpServer.Start(
                hub,
                new DebugHttpOptions
                {
                    AutoDispatch = false,
                    RequestTimeout = TimeSpan.FromSeconds(5),
                    MaxConcurrentRequests = 4,
                    MaxQueuedRequests = 1,
                }
            );
            try
            {
                using var client = new HttpClient { BaseAddress = shutdownServer.BaseUri };
                var req1 = client.GetAsync("/health");
                var req2 = client.GetAsync("/health");
                var rejected = await Task.WhenAny(req1, req2);
                var queued = rejected == req1 ? req2 : req1;

                Assert.That((await rejected).StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
                Assert.That(queued.IsCompleted, Is.False);

                await shutdownServer.StopAsync();

                var resp = await queued;
                Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
            }
            finally
            {
                shutdownServer.Dispose();
            }
        }

        [Test]
        public async Task PumpMode_AfterTimeout_PumpDoesNotExecuteSideEffect()
        {
            var hub = new DebugHub();
            var invoked = 0;
            using var reg = hub.Scope().AddButton("side.effect", () => invoked++).Build();

            using var server = DebugHttpServer.Start(
                hub,
                new DebugHttpOptions { AutoDispatch = false, RequestTimeout = TimeSpan.FromMilliseconds(150) }
            );
            using var client = new HttpClient { BaseAddress = server.BaseUri };

            var resp = await client.PostAsync("/controls/side.effect/invoke", new StringContent(string.Empty));
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.GatewayTimeout));
            Assert.That(server.Pump(), Is.EqualTo(0));
            Assert.That(invoked, Is.EqualTo(0));
        }

        [Test]
        public async Task Limits_MaxConcurrentRequestsAndMaxQueuedRequests_Return503()
        {
            var hub = new DebugHub();
            using var entered = new ManualResetEventSlim(false);
            using var release = new ManualResetEventSlim(false);
            using var reg = hub.Scope()
                .AddSection("blocking", () =>
                {
                    entered.Set();
                    release.Wait(TimeSpan.FromSeconds(5));
                    return new { ok = true };
                })
                .Build();

            using (
                var concurrencyServer = DebugHttpServer.Start(hub, options =>
                    options
                        .WithAutoDispatch(true)
                        .WithMaxConcurrentRequests(1)
                        .WithMaxQueuedRequests(8)
                        .WithRequestTimeout(TimeSpan.FromSeconds(5))
                )
            )
            {
                using var client = new HttpClient { BaseAddress = concurrencyServer.BaseUri };
                var inFlightTask = client.GetAsync("/sections/blocking");
                Assert.That(entered.Wait(TimeSpan.FromSeconds(5)), Is.True);

                try
                {
                    var overflow = await client.GetAsync("/health");
                    Assert.That(overflow.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
                }
                finally
                {
                    release.Set();
                }

                var completed = await inFlightTask;
                Assert.That(completed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            using (
                var queueServer = DebugHttpServer.Start(hub, options =>
                    options
                        .WithAutoDispatch(false)
                        .WithMaxConcurrentRequests(8)
                        .WithMaxQueuedRequests(1)
                        .WithRequestTimeout(TimeSpan.FromSeconds(5))
                )
            )
            {
                using var client = new HttpClient { BaseAddress = queueServer.BaseUri };
                var req1 = client.GetAsync("/health");
                var req2 = client.GetAsync("/health");

                var first = await Task.WhenAny(req1, req2);
                var second = first == req1 ? req2 : req1;
                Assert.That((await first).StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));

                Assert.That(queueServer.Pump(), Is.EqualTo(1));
                Assert.That((await second).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }
        }

        [Test]
        public async Task SecurityAndProtocolHeaders_OriginHostWwwAuthenticateAndAllow()
        {
            var hub = new DebugHub();
            using var reg = hub.Scope().AddButton("btn", () => { }).Build();

            using var server = DebugHttpServer.Start(
                hub,
                new DebugHttpOptions { AutoDispatch = true, BearerToken = "top-secret" }
            );
            using var client = new HttpClient { BaseAddress = server.BaseUri };

            // Origin header -> 403
            using (var originReq = new HttpRequestMessage(HttpMethod.Get, "/health"))
            {
                originReq.Headers.Add("Origin", "http://evil.example");
                originReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "top-secret");
                var originResp = await client.SendAsync(originReq);
                Assert.That(originResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            }

            // Mismatched Host header -> 403
            using (var tcp = new TcpClient())
            {
                await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
                using var stream = tcp.GetStream();
                var rawRequest =
                    $"GET http://127.0.0.1:{server.BoundPort}/health HTTP/1.1\r\n"
                    + $"Host: evil.example:{server.BoundPort}\r\n"
                    + "Authorization: Bearer top-secret\r\n"
                    + "Connection: close\r\n\r\n";
                var reqBytes = Encoding.ASCII.GetBytes(rawRequest);
                await stream.WriteAsync(reqBytes);
                using var reader = new StreamReader(stream, Encoding.ASCII);
                var statusLine = await reader.ReadLineAsync();
                Assert.That(statusLine, Does.Contain("403"));
            }

            // 401 includes WWW-Authenticate: Bearer
            var unauthResp = await client.GetAsync("/health");
            Assert.That(unauthResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(unauthResp.Headers.WwwAuthenticate.ToString(), Does.Contain("Bearer"));

            // 405 includes Allow header
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "top-secret");
            var wrongGetMethod = await client.PostAsync("/health", new StringContent(string.Empty));
            Assert.That(wrongGetMethod.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            Assert.That(wrongGetMethod.Content.Headers.Allow, Contains.Item("GET"));

            var wrongPostMethod = await client.GetAsync("/controls/btn/invoke");
            Assert.That(wrongPostMethod.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            Assert.That(wrongPostMethod.Content.Headers.Allow, Contains.Item("POST"));
        }

        [Test]
        public async Task RoutingValidation_EmptyControlIdQueryValidationAndOperationNotSupported()
        {
            var hub = new DebugHub();
            var toggle = false;
            var executedCount = 0;
            hub.ControlExecuted += _ => executedCount++;

            using var reg = hub.Scope()
                .AddSection("a", () => new { x = 1 })
                .AddButton("btn", () => { })
                .AddToggle("flag", () => toggle, v => toggle = v)
                .Build();

            using var server = DebugHttpServer.Start(hub, new DebugHttpOptions { AutoDispatch = true });
            using var client = new HttpClient { BaseAddress = server.BaseUri };

            // Empty control ID -> 404 without firing ControlExecuted
            var emptyInvoke = await client.PostAsync("/controls//invoke", new StringContent(string.Empty));
            Assert.That(emptyInvoke.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            var emptyValue = await client.PostAsync(
                "/controls//value",
                new StringContent("{\"value\":true}", Encoding.UTF8, "application/json")
            );
            Assert.That(emptyValue.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(executedCount, Is.EqualTo(0));

            // Invalid snapshot section query -> 400
            var emptySectionQuery = await client.GetAsync("/snapshot?section=");
            Assert.That(emptySectionQuery.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            var multiSectionQuery = await client.GetAsync("/snapshot?section=a&section=b");
            Assert.That(multiSectionQuery.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            // OperationNotSupported -> 400
            var setButtonValue = await client.PostAsync(
                "/controls/btn/value",
                new StringContent("{\"value\":1}", Encoding.UTF8, "application/json")
            );
            Assert.That(setButtonValue.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            var invokeToggle = await client.PostAsync("/controls/flag/invoke", new StringContent(string.Empty));
            Assert.That(invokeToggle.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }

        [Test]
        public async Task Pump_MaxRequests_SplitsQueuedWorkAcrossCalls()
        {
            var hub = new DebugHub();
            using var server = DebugHttpServer.Start(
                hub,
                new DebugHttpOptions
                {
                    AutoDispatch = false,
                    MaxConcurrentRequests = 8,
                    MaxQueuedRequests = 3,
                    RequestTimeout = TimeSpan.FromSeconds(5),
                }
            );
            using var client = new HttpClient { BaseAddress = server.BaseUri };

            var tasks = new[]
            {
                client.GetAsync("/health"),
                client.GetAsync("/health"),
                client.GetAsync("/health"),
                client.GetAsync("/health"),
            };

            var rejected = await Task.WhenAny(tasks);
            Assert.That((await rejected).StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));

            Assert.That(server.Pump(2), Is.EqualTo(2));
            Assert.That(server.Pump(2), Is.EqualTo(1));

            foreach (var task in tasks)
            {
                if (task == rejected)
                    continue;

                var resp = await task;
                Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }
        }

        [Test]
        public async Task Options_MutatingAfterStart_DoesNotAffectRunningServer()
        {
            var hub = new DebugHub();
            var options = new DebugHttpOptions
            {
                AutoDispatch = true,
                BearerToken = "initial-token",
                MaxRequestBodyBytes = 1024,
            };

            using var server = DebugHttpServer.Start(hub, options);
            options.BearerToken = null;
            options.AutoDispatch = false;
            options.MaxRequestBodyBytes = 1;

            using var client = new HttpClient { BaseAddress = server.BaseUri };
            var unauth = await client.GetAsync("/health");
            Assert.That(unauth.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "initial-token");
            var ok = await client.GetAsync("/health");
            Assert.That(ok.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        [Test]
        public void OptionsAndLifecycle_ValidationAndIdempotentDispose()
        {
            var hub = new DebugHub();
            Assert.Throws<ArgumentNullException>(() => new DebugHttpServer(null!));
            Assert.Throws<ArgumentException>(() => new DebugHttpServer(hub, new DebugHttpOptions { Host = "   " }));
            Assert.Throws<ArgumentException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { Host = "bad host" })
            );
            Assert.Throws<ArgumentException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { Host = "127.0.0.1:8080" })
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { Port = -1 })
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { Port = 70000 })
            );
            Assert.Throws<ArgumentException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { BearerToken = string.Empty })
            );
            Assert.Throws<ArgumentException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { BearerToken = "   " })
            );
            Assert.Throws<ArgumentException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { Host = "0.0.0.0", BearerToken = null })
            );
            Assert.Throws<ArgumentException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { Host = "+", BearerToken = null })
            );
            Assert.Throws<ArgumentException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { Host = "*", BearerToken = null })
            );
            Assert.Throws<ArgumentException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { Host = "example.com", BearerToken = null })
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { MaxRequestBodyBytes = 0 })
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { RequestTimeout = TimeSpan.Zero })
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { MaxConcurrentRequests = 0 })
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { MaxQueuedRequests = 0 })
            );

            var server = DebugHttpServer.Start(hub, new DebugHttpOptions { AutoDispatch = true });
            Assert.Throws<InvalidOperationException>(() => server.Start());
            Assert.Throws<ArgumentOutOfRangeException>(() => server.Pump(0));

            server.Dispose();
            server.Dispose();
            Assert.Throws<ObjectDisposedException>(() => server.Start());
        }
    }
}
