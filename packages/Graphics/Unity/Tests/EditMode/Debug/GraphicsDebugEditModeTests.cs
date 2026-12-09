using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Signals;
using UnityKits.Graphics.Debug;

namespace UnityKits.Graphics.Debug.Tests.EditMode
{
    public sealed class GraphicsDebugEditModeTests
    {
        [Test]
        public void BindDebug_ValidatesArguments()
        {
            var service = new GraphicsService(new FakeApplier(), new FakeDisplaySource());
            using var hub = SignalHost.Create().Build();
            IGraphicsService? nullService = null;

            Assert.That(() => nullService!.BindDebug(hub), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => service.BindDebug(null!), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => service.BindDebug(hub, sectionName: ""), Throws.TypeOf<ArgumentException>());
            Assert.That(() => service.BindDebug(hub, sectionName: "   "), Throws.TypeOf<ArgumentException>());
            Assert.That(() => service.BindDebug(hub, controlPrefix: ""), Throws.TypeOf<ArgumentException>());
            Assert.That(() => service.BindDebug(hub, controlPrefix: "   "), Throws.TypeOf<ArgumentException>());
            Assert.That(
                () => service.BindDebug(hub, maxTargetFrameRate: 0),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                () => service.BindDebug(hub, maxTargetFrameRate: -1),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
        }

        [Test]
        public async Task BindDebug_CapturesFullSnapshotMutatesControlsAndUnregistersOnDispose()
        {
            var display = new FakeDisplaySource();
            var service = new GraphicsService(new FakeApplier(), display);
            using var hub = SignalHost.Create().Build();

            using (service.BindDebug(hub))
            {
                var snapshot = hub.CaptureSnapshot();
                Assert.That(snapshot.Sections.Count, Is.EqualTo(1));
                Assert.That(snapshot.Sections[0].Name, Is.EqualTo("graphics"));

                Assert.That(snapshot.Sections[0].Data.HasValue, Is.True);
                var data = snapshot.Sections[0].Data!.Value;
                Assert.That(data.GetProperty("width").GetInt32(), Is.EqualTo(1280));
                Assert.That(data.GetProperty("height").GetInt32(), Is.EqualTo(720));
                Assert.That(data.GetProperty("refreshRateHz").GetDouble(), Is.EqualTo(60d).Within(0.01));
                Assert.That(data.GetProperty("fullScreenMode").GetString(), Is.EqualTo("Windowed"));
                Assert.That(data.GetProperty("isFullScreen").GetBoolean(), Is.False);
                Assert.That(data.GetProperty("qualityLevel").GetInt32(), Is.EqualTo(1));
                Assert.That(data.GetProperty("qualityLevelName").GetString(), Is.EqualTo("Medium"));
                Assert.That(data.GetProperty("vSyncCount").GetInt32(), Is.EqualTo(0));
                Assert.That(data.GetProperty("vSyncEnabled").GetBoolean(), Is.False);
                Assert.That(data.GetProperty("targetFrameRate").GetInt32(), Is.EqualTo(60));
                Assert.That(data.GetProperty("availableResolutions").GetArrayLength(), Is.EqualTo(2));
                Assert.That(data.GetProperty("availableQualityLevels").GetArrayLength(), Is.EqualTo(3));

                await hub.SetValueAsync("graphics.fullScreen", true);
                Assert.That(service.IsFullScreen, Is.True);

                await hub.SetValueAsync("graphics.fullScreenMode", "ExclusiveFullScreen");
                Assert.That(service.FullScreenMode, Is.EqualTo(DisplayFullScreenMode.ExclusiveFullScreen));

                // Reject numeric and undefined enum strings without throwing
                await hub.SetValueAsync("graphics.fullScreenMode", "999");
                await hub.SetValueAsync("graphics.fullScreenMode", "-1");
                Assert.That(service.FullScreenMode, Is.EqualTo(DisplayFullScreenMode.ExclusiveFullScreen));

                await hub.SetValueAsync("graphics.vSync", true);
                Assert.That(service.VSyncEnabled, Is.True);

                await hub.SetValueAsync("graphics.vSyncCount", 2.6);
                Assert.That(service.VSyncCount, Is.EqualTo(3));

                await hub.SetValueAsync("graphics.targetFrameRate", 143.6);
                Assert.That(service.TargetFrameRate, Is.EqualTo(144));

                // Reject NaN and Infinity on sliders
                Assert.That(hub.TryGetNode("graphics.vSyncCount", out var vSyncNode), Is.True);
                Assert.That(vSyncNode!.Kind, Is.EqualTo(SignalNodeKind.Slider));
                Assert.That(hub.TryGetNode("graphics.targetFrameRate", out var fpsNode), Is.True);
                Assert.That(fpsNode!.Kind, Is.EqualTo(SignalNodeKind.Slider));
                static async Task AssertThrowsOutOfRangeAsync(Func<Task> action)
                {
                    try
                    {
                        await action();
                        Assert.Fail("Expected ArgumentOutOfRangeException was not thrown.");
                    }
                    catch (ArgumentOutOfRangeException) { }
                }

                await AssertThrowsOutOfRangeAsync(() => hub.SetValueAsync("graphics.vSyncCount", double.NaN));
                await AssertThrowsOutOfRangeAsync(() =>
                    hub.SetValueAsync("graphics.vSyncCount", double.PositiveInfinity)
                );
                await AssertThrowsOutOfRangeAsync(() => hub.SetValueAsync("graphics.targetFrameRate", double.NaN));
                await AssertThrowsOutOfRangeAsync(() =>
                    hub.SetValueAsync("graphics.targetFrameRate", double.NegativeInfinity)
                );
                Assert.That(service.VSyncCount, Is.EqualTo(3));
                Assert.That(service.TargetFrameRate, Is.EqualTo(144));

                await hub.SetValueAsync("graphics.qualityLevel", "High");
                Assert.That(service.QualityLevel, Is.EqualTo(2));

                await hub.SetValueAsync("graphics.resolution", "1920x1080");
                Assert.That(
                    service.Resolution,
                    Is.EqualTo(new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(120)))
                );

                display.CurrentTargetFrameRate = 30;
                await hub.InvokeAsync("graphics.refresh");
                Assert.That(service.TargetFrameRate, Is.EqualTo(30));
            }

            Assert.That(hub.CaptureSnapshot().Sections, Is.Empty);
            Assert.That(hub.CaptureSnapshot().Nodes, Is.Empty);
        }

        [Test]
        public void BindDebug_OmitsQualityControlWhenEmptyAndHandlesUnspecifiedRefreshRate()
        {
            var display = new FakeDisplaySource
            {
                CurrentResolution = new DisplayResolution(1280, 720),
                QualityLevelNames = Array.Empty<string>(),
            };
            var service = new GraphicsService(new FakeApplier(), display);
            using var hub = SignalHost.Create().Build();

            using (service.BindDebug(hub))
            {
                var sectionData = hub.CaptureSnapshot().Sections[0].Data;
                Assert.That(sectionData.HasValue, Is.True);
                var data = sectionData!.Value;
                Assert.That(data.GetProperty("refreshRateHz").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(hub.TryGetNode("graphics.qualityLevel", out _), Is.False);
            }
        }

        private sealed class FakeApplier : IGraphicsApplier
        {
            public void ApplyResolution(DisplayResolution resolution, DisplayFullScreenMode fullScreenMode) { }

            public void ApplyQualityLevel(int qualityLevel, bool applyExpensiveChanges = true) { }

            public void ApplyVSyncCount(int vSyncCount) { }

            public void ApplyTargetFrameRate(int targetFrameRate) { }
        }

        private sealed class FakeDisplaySource : IGraphicsDisplaySource
        {
            public DisplayResolution CurrentResolution { get; set; } =
                new DisplayResolution(1280, 720, DisplayRefreshRate.FromHz(60));
            public DisplayFullScreenMode CurrentFullScreenMode { get; set; } = DisplayFullScreenMode.Windowed;
            public IReadOnlyList<DisplayResolution> AvailableResolutions { get; set; } =
                new[]
                {
                    new DisplayResolution(1280, 720, DisplayRefreshRate.FromHz(60)),
                    new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(120)),
                };
            public IReadOnlyList<string> QualityLevelNames { get; set; } = new[] { "Low", "Medium", "High" };
            public int CurrentQualityLevel { get; set; } = 1;
            public int CurrentVSyncCount { get; set; }
            public int CurrentTargetFrameRate { get; set; } = 60;
        }
    }
}
