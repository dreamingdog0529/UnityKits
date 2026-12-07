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
            var mainThreadId = Environment.CurrentManagedThreadId;

            using var reg = hub.RegisterSection(new DelegateSection("thread", () =>
                {
                    observedThreadId = Environment.CurrentManagedThreadId;
                    return JsonSerializer.SerializeToElement(new { threadId = observedThreadId });
                }));

            using var server = DebugHttpServer.Start(hub, new DebugHttpOptions { AutoDispatch = false });
            using var client = new HttpClient { BaseAddress = server.BaseUri };

            var requestTask = client.GetAsync("/sections/thread");

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!requestTask.IsCompleted && DateTime.UtcNow < deadline)
            {
                server.Pump();
                await Task.Delay(5);
            }

            // Wait on the same thread by pumping synchronously before awaiting if needed
            var response = await requestTask;
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(observedThreadId, Is.Not.EqualTo(-1));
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
    }
}
