using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.AssetLoading;
using UnityKits.AssetLoading.Debug;
using UnityKits.Debug.Http;
using UnityKits.Debug.Signals;
using UnityKits.Firebase.Core;
using UnityKits.Firebase.Core.Debug;
using UnityKits.Graphics;
using UnityKits.Graphics.Debug;
using UnityKits.Lifecycle;
using UnityKits.Lifecycle.Debug;
using UnityKits.Pooling;
using UnityKits.Pooling.Debug;
using UnityKits.Time;
using UnityKits.Time.Debug;

namespace UnityKits.Debug.Adapters.Tests
{
    public sealed class DebugAdaptersIntegrationTests
    {
        private sealed class TestChannels : ITimeChannelSet
        {
            public sealed class GameplayChannel : TimeChannel
            {
                public GameplayChannel()
                    : base("Gameplay", "Gameplay", null) { }
            }

            public GameplayChannel Gameplay { get; } = new();

            public TimeChannel[] GetRootChannels() => new TimeChannel[] { Gameplay };
        }

        private sealed class DummyPolicy : IPooledObjectPolicy<object>
        {
            public object Create() => new();

            public void OnRent(object item) { }

            public void OnReturn(object item) { }

            public void OnDestroy(object item) { }
        }

        private static Task<HttpResponseMessage> PostCommandAsync(
            HttpClient client,
            string nodeId,
            string action,
            object? value = null
        )
        {
            var payload = value is null
                ? JsonSerializer.Serialize(
                    new
                    {
                        nodeId,
                        action,
                        wait = true,
                    }
                )
                : JsonSerializer.Serialize(
                    new
                    {
                        nodeId,
                        action,
                        arguments = new Dictionary<string, object> { [SignalActions.ValueArgument] = value },
                        wait = true,
                    }
                );
            return client.PostAsync("/v1/commands", new StringContent(payload, Encoding.UTF8, "application/json"));
        }

        [Test]
        public async Task TimeLifecyclePoolingAdapters_EndToEndOverHttp_InspectAndMutateLiveState()
        {
            using var host = SignalHost.Create().Build();
            var time = new Time<TestChannels>();
            using var lifecycle = new AppLifecycle();
            using var pool = new ObjectPool<object>(new DummyPolicy(), maxCapacity: 16);
            pool.Prewarm(3);
            var rented = pool.Rent();

            using var timeBinding = time.BindDebug(host);
            using var lifecycleBinding = lifecycle.BindDebug(host);
            using var poolBinding = pool.BindDebug(host, "bullets");

            using var server = DebugHttpServer.Create(host).WithAutoDispatch().Build().Start();
            using var client = new HttpClient { BaseAddress = server.Endpoint };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", server.Token);

            // 1. Inspect full snapshot via HTTP
            var snapResp = await client.GetAsync("/v1/snapshot");
            Assert.That(snapResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await snapResp.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("sections").GetArrayLength(), Is.EqualTo(3));
            }

            // 2. Mutate Time scale via HTTP and verify Tick honors new scale
            var setScale = await PostCommandAsync(client, "time.Gameplay.scale", SignalActions.SetValue, 0.5);
            Assert.That(setScale.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(time.Channels.Gameplay.Scale, Is.EqualTo(0.5f).Within(0.001f));

            time.Tick(1.0f);
            Assert.That(time.Channels.Gameplay.DeltaTime, Is.EqualTo(0.5f).Within(0.001f));

            // 3. Pause all, step frame, and reset all via HTTP
            var pauseAll = await PostCommandAsync(client, "time.pauseAll", "invoke");
            Assert.That(pauseAll.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(time.IsGloballyPaused, Is.True);

            var elapsedBeforeStep = time.Channels.Gameplay.ElapsedTime;
            var stepFrame = await PostCommandAsync(client, "time.stepFrame", "invoke");
            Assert.That(stepFrame.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(time.Channels.Gameplay.ElapsedTime, Is.GreaterThan(elapsedBeforeStep));

            var resetAll = await PostCommandAsync(client, "time.resetAll", "invoke");
            Assert.That(resetAll.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(time.IsGloballyPaused, Is.False);
            Assert.That(time.Channels.Gameplay.Scale, Is.EqualTo(1.0f).Within(0.001f));

            // 4. Toggle Lifecycle paused and invoke lowMemory via HTTP
            var lowMemoryCount = 0;
            lifecycle.LowMemory += () => lowMemoryCount++;

            var setPaused = await PostCommandAsync(client, "lifecycle.paused", SignalActions.SetValue, true);
            Assert.That(setPaused.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(lifecycle.IsPaused, Is.True);
            Assert.That(lifecycle.IsActive, Is.False);

            var lowMemoryResp = await PostCommandAsync(client, "lifecycle.lowMemory", "invoke");
            Assert.That(lowMemoryResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(lowMemoryCount, Is.EqualTo(1));

            var lifecycleSecResp = await client.GetAsync("/v1/sections/lifecycle");
            Assert.That(lifecycleSecResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await lifecycleSecResp.Content.ReadAsStringAsync()))
            {
                var data = doc.RootElement.GetProperty("data");
                Assert.That(data.GetProperty("isPaused").GetBoolean(), Is.True);
                Assert.That(data.GetProperty("isActive").GetBoolean(), Is.False);
            }

            // 5. Inspect Pooling counts and clear inactive via HTTP
            var poolSecResp = await client.GetAsync("/v1/sections/pooling.bullets");
            Assert.That(poolSecResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await poolSecResp.Content.ReadAsStringAsync()))
            {
                var data = doc.RootElement.GetProperty("data");
                Assert.That(data.GetProperty("countActive").GetInt32(), Is.EqualTo(1));
                Assert.That(data.GetProperty("countInactive").GetInt32(), Is.EqualTo(2));
                Assert.That(data.GetProperty("peakActive").GetInt32(), Is.EqualTo(1));
                Assert.That(data.GetProperty("totalRented").GetInt64(), Is.EqualTo(1));
                Assert.That(data.GetProperty("totalCreated").GetInt64(), Is.EqualTo(3));
            }

            var clearPool = await PostCommandAsync(client, "pooling.bullets.clear", "invoke");
            Assert.That(clearPool.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(pool.CountInactive, Is.EqualTo(0));
            Assert.That(pool.CountActive, Is.EqualTo(1));

            rented.Dispose();
        }

        private sealed class FakeGraphicsApplier : IGraphicsApplier
        {
            public void ApplyResolution(DisplayResolution resolution, DisplayFullScreenMode fullScreenMode) { }

            public void ApplyQualityLevel(int qualityLevel, bool applyExpensiveChanges = true) { }

            public void ApplyVSyncCount(int vSyncCount) { }

            public void ApplyTargetFrameRate(int targetFrameRate) { }
        }

        private sealed class FakeGraphicsDisplaySource : IGraphicsDisplaySource
        {
            public DisplayResolution CurrentResolution { get; set; } =
                new DisplayResolution(1280, 720, DisplayRefreshRate.FromHz(60));
            public DisplayFullScreenMode CurrentFullScreenMode { get; set; } = DisplayFullScreenMode.Windowed;
            public IReadOnlyList<DisplayResolution> AvailableResolutions { get; set; } =
                new[]
                {
                    new DisplayResolution(1280, 720, DisplayRefreshRate.FromHz(60)),
                    new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(144)),
                };
            public IReadOnlyList<string> QualityLevelNames { get; set; } = new[] { "Low", "High" };
            public int CurrentQualityLevel { get; set; }
            public int CurrentVSyncCount { get; set; }
            public int CurrentTargetFrameRate { get; set; } = 60;
        }

        [Test]
        public async Task GraphicsAdapter_EndToEndOverHttp_InspectAndMutateLiveState()
        {
            using var host = SignalHost.Create().Build();
            var display = new FakeGraphicsDisplaySource();
            var graphics = new GraphicsService(new FakeGraphicsApplier(), display);
            using var binding = graphics.BindDebug(host);

            using var server = DebugHttpServer.Create(host).WithAutoDispatch().Build().Start();
            using var client = new HttpClient { BaseAddress = server.Endpoint };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", server.Token);

            var setFullScreen = await PostCommandAsync(client, "graphics.fullScreen", SignalActions.SetValue, true);
            Assert.That(setFullScreen.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(graphics.IsFullScreen, Is.True);

            var setResolution = await PostCommandAsync(
                client,
                "graphics.resolution",
                SignalActions.SetValue,
                "1920x1080"
            );
            Assert.That(setResolution.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(graphics.ResolutionWidth, Is.EqualTo(1920));
            Assert.That(graphics.ResolutionHeight, Is.EqualTo(1080));

            var setVSync = await PostCommandAsync(client, "graphics.vSyncCount", SignalActions.SetValue, 2);
            Assert.That(setVSync.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(graphics.VSyncCount, Is.EqualTo(2));

            var setQuality = await PostCommandAsync(client, "graphics.qualityLevel", SignalActions.SetValue, "High");
            Assert.That(setQuality.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(graphics.QualityLevel, Is.EqualTo(1));

            var secResp = await client.GetAsync("/v1/sections/graphics");
            Assert.That(secResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var doc = JsonDocument.Parse(await secResp.Content.ReadAsStringAsync()))
            {
                var data = doc.RootElement.GetProperty("data");
                Assert.That(data.GetProperty("width").GetInt32(), Is.EqualTo(1920));
                Assert.That(data.GetProperty("height").GetInt32(), Is.EqualTo(1080));
                Assert.That(data.GetProperty("isFullScreen").GetBoolean(), Is.True);
                Assert.That(data.GetProperty("vSyncCount").GetInt32(), Is.EqualTo(2));
                Assert.That(data.GetProperty("qualityLevelName").GetString(), Is.EqualTo("High"));
            }
        }

        private sealed class FakeAssetBackend : IAssetBackend
        {
            public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
                where T : class
            {
                return new ValueTask<LoadedAsset<T>>(new LoadedAsset<T>(Activator.CreateInstance<T>()));
            }
        }

        [Test]
        public async Task AssetLoadingAdapter_EndToEndOverHttp_InspectsLoadedEntriesAndStats()
        {
            using var host = SignalHost.Create().Build();
            using var loader = new AssetLoader(new FakeAssetBackend());
            using var binding = loader.BindDebug(host, "scene");

            using var lease1 = await loader.LoadAsync<object>("ui/title");
            using var lease2 = lease1.Retain();

            using var server = DebugHttpServer.Create(host).WithAutoDispatch().Build().Start();
            using var client = new HttpClient { BaseAddress = server.Endpoint };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", server.Token);

            var secResp = await client.GetAsync("/v1/sections/assetLoading.scene");
            Assert.That(secResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var doc = JsonDocument.Parse(await secResp.Content.ReadAsStringAsync());
            var data = doc.RootElement.GetProperty("data");
            Assert.That(data.GetProperty("loaderName").GetString(), Is.EqualTo("scene"));
            Assert.That(data.GetProperty("loadedCount").GetInt32(), Is.EqualTo(1));
            Assert.That(data.GetProperty("totalLeaseCount").GetInt32(), Is.EqualTo(2));
            Assert.That(data.GetProperty("totalLoads").GetInt64(), Is.EqualTo(1));
            Assert.That(data.GetProperty("entries").GetArrayLength(), Is.EqualTo(1));
            Assert.That(data.GetProperty("entries")[0].GetProperty("address").GetString(), Is.EqualTo("ui/title"));
            Assert.That(data.GetProperty("entries")[0].GetProperty("leaseCount").GetInt32(), Is.EqualTo(2));
        }

        private sealed class FakeFirebaseBackend : IFirebaseBackend
        {
            public ValueTask<FirebaseDependencyStatus> CheckAndFixDependenciesAsync(
                CancellationToken cancellationToken = default
            ) => new(FirebaseDependencyStatus.Available);

            public ValueTask<bool> EnsureAppCreatedAsync(CancellationToken cancellationToken = default) => new(true);
        }

        [Test]
        public async Task FirebaseCoreAdapter_EndToEndOverHttp_InspectsInitStateAndStats()
        {
            using var host = SignalHost.Create().Build();
            using var core = FirebaseCore.Create(new FakeFirebaseBackend()).Build();
            using var binding = core.BindDebug(host, "primary");

            await core.EnsureInitializedAsync();

            using var server = DebugHttpServer.Create(host).WithAutoDispatch().Build().Start();
            using var client = new HttpClient { BaseAddress = server.Endpoint };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", server.Token);

            var secResp = await client.GetAsync("/v1/sections/firebaseCore.primary");
            Assert.That(secResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var doc = JsonDocument.Parse(await secResp.Content.ReadAsStringAsync());
            var data = doc.RootElement.GetProperty("data");
            Assert.That(data.GetProperty("instanceName").GetString(), Is.EqualTo("primary"));
            Assert.That(data.GetProperty("state").GetString(), Is.EqualTo("Ready"));
            Assert.That(data.GetProperty("isReady").GetBoolean(), Is.True);
            Assert.That(data.GetProperty("totalRuns").GetInt32(), Is.EqualTo(1));
            Assert.That(data.GetProperty("lastResult").GetProperty("isSuccess").GetBoolean(), Is.True);
        }
    }
}
