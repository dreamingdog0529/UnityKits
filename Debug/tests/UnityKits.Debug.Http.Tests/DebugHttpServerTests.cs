using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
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

            // 504 Timeout when nobody pumps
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

            // 503 ServiceUnavailable when stopped while request is queued
            var shutdownServer = DebugHttpServer.Start(
                hub,
                new DebugHttpOptions { AutoDispatch = false, RequestTimeout = TimeSpan.FromSeconds(5) }
            );
            try
            {
                using var client = new HttpClient { BaseAddress = shutdownServer.BaseUri };
                var pendingTask = client.GetAsync("/health");
                await Task.Delay(50);
                await shutdownServer.StopAsync();

                try
                {
                    var resp = await pendingTask;
                    Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
                }
                catch (HttpRequestException)
                {
                    // Listener closure may reset connection before 503 flushes; acceptable on shutdown
                }
            }
            finally
            {
                shutdownServer.Dispose();
            }
        }

        [Test]
        public void OptionsAndLifecycle_ValidationAndIdempotentDispose()
        {
            var hub = new DebugHub();
            Assert.Throws<ArgumentNullException>(() => new DebugHttpServer(null!));
            Assert.Throws<ArgumentException>(() => new DebugHttpServer(hub, new DebugHttpOptions { Host = "   " }));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { Port = -1 })
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { Port = 70000 })
            );
            Assert.Throws<ArgumentException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { BearerToken = "   " })
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { MaxRequestBodyBytes = 0 })
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new DebugHttpServer(hub, new DebugHttpOptions { RequestTimeout = TimeSpan.Zero })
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
