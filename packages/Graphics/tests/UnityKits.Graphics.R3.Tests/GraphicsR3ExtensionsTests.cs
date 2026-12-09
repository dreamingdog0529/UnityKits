using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;

namespace UnityKits.Graphics.R3.Tests
{
    public sealed class GraphicsR3ExtensionsTests
    {
        private StubDisplaySource _display = null!;
        private GraphicsService _service = null!;

        [SetUp]
        public void SetUp()
        {
            _display = new StubDisplaySource();
            _service = new GraphicsService(new NoopApplier(), _display);
        }

        [Test]
        public void ObserveMethods_ReplayCurrentAndEmitUpdatesUntilDisposed()
        {
            var resolutions = new List<DisplayResolution>();
            var widths = new List<int>();
            var heights = new List<int>();
            var modes = new List<DisplayFullScreenMode>();
            var fullScreens = new List<bool>();
            var qualities = new List<int>();
            var qualityNames = new List<string?>();
            var vSyncCounts = new List<int>();
            var vSyncEnableds = new List<bool>();
            var frameRates = new List<int>();
            var snapshots = new List<GraphicsSettingsSnapshot>();

            var subs = new DisposableBag();
            _service.ObserveResolution().Subscribe(resolutions.Add).AddTo(ref subs);
            _service.ObserveResolutionWidth().Subscribe(widths.Add).AddTo(ref subs);
            _service.ObserveResolutionHeight().Subscribe(heights.Add).AddTo(ref subs);
            _service.ObserveFullScreenMode().Subscribe(modes.Add).AddTo(ref subs);
            _service.ObserveIsFullScreen().Subscribe(fullScreens.Add).AddTo(ref subs);
            _service.ObserveQualityLevel().Subscribe(qualities.Add).AddTo(ref subs);
            _service.ObserveQualityLevelName().Subscribe(qualityNames.Add).AddTo(ref subs);
            _service.ObserveVSyncCount().Subscribe(vSyncCounts.Add).AddTo(ref subs);
            _service.ObserveVSyncEnabled().Subscribe(vSyncEnableds.Add).AddTo(ref subs);
            _service.ObserveTargetFrameRate().Subscribe(frameRates.Add).AddTo(ref subs);
            _service.ObserveSettings().Subscribe(snapshots.Add).AddTo(ref subs);

            _service.SetResolution(1280, 960);
            _service.SetResolution(1920, 960);
            _service.SetFullScreen(true);
            _service.SetQualityLevel(2);
            _service.SetVSyncCount(2);
            _service.SetTargetFrameRate(144);

            subs.Dispose();

            _service.SetResolution(2560, 1440);
            _service.SetFullScreen(false);
            _service.SetQualityLevel(0);
            _service.SetVSyncEnabled(false);
            _service.SetTargetFrameRate(30);

            Assert.That(
                resolutions,
                Is.EqualTo(
                    new List<DisplayResolution>
                    {
                        new DisplayResolution(1280, 720),
                        new DisplayResolution(1280, 960),
                        new DisplayResolution(1920, 960),
                    }
                )
            );
            Assert.That(widths, Is.EqualTo(new List<int> { 1280, 1920 }));
            Assert.That(heights, Is.EqualTo(new List<int> { 720, 960 }));
            Assert.That(
                modes,
                Is.EqualTo(
                    new List<DisplayFullScreenMode>
                    {
                        DisplayFullScreenMode.Windowed,
                        DisplayFullScreenMode.FullScreenWindow,
                    }
                )
            );
            Assert.That(fullScreens, Is.EqualTo(new List<bool> { false, true }));
            Assert.That(qualities, Is.EqualTo(new List<int> { 1, 2 }));
            Assert.That(qualityNames, Is.EqualTo(new List<string?> { "Medium", "High" }));
            Assert.That(vSyncCounts, Is.EqualTo(new List<int> { 0, 2 }));
            Assert.That(vSyncEnableds, Is.EqualTo(new List<bool> { false, true }));
            Assert.That(frameRates, Is.EqualTo(new List<int> { 60, 144 }));
            Assert.That(snapshots.Count, Is.EqualTo(7));
            Assert.That(snapshots[0].Resolution, Is.EqualTo(new DisplayResolution(1280, 720)));
            Assert.That(snapshots[1].Resolution, Is.EqualTo(new DisplayResolution(1280, 960)));
            Assert.That(snapshots[2].Resolution, Is.EqualTo(new DisplayResolution(1920, 960)));
            Assert.That(snapshots[3].FullScreenMode, Is.EqualTo(DisplayFullScreenMode.FullScreenWindow));
            Assert.That(snapshots[4].QualityLevel, Is.EqualTo(2));
            Assert.That(snapshots[5].VSyncCount, Is.EqualTo(2));
            Assert.That(snapshots[6].TargetFrameRate, Is.EqualTo(144));
        }

        [Test]
        public void ObserveMethods_ReplayCurrentFalse_SkipsInitialValue()
        {
            var quality = new List<int>();
            var qualityNames = new List<string?>();
            var widths = new List<int>();
            var heights = new List<int>();

            var subs = new DisposableBag();
            _service.ObserveQualityLevel(replayCurrent: false).Subscribe(quality.Add).AddTo(ref subs);
            _service.ObserveQualityLevelName(replayCurrent: false).Subscribe(qualityNames.Add).AddTo(ref subs);
            _service.ObserveResolutionWidth(replayCurrent: false).Subscribe(widths.Add).AddTo(ref subs);
            _service.ObserveResolutionHeight(replayCurrent: false).Subscribe(heights.Add).AddTo(ref subs);

            Assert.That(quality, Is.Empty);
            Assert.That(qualityNames, Is.Empty);
            Assert.That(widths, Is.Empty);
            Assert.That(heights, Is.Empty);

            _service.SetQualityLevel(2);
            _service.SetResolution(1280, 1080);
            _service.SetResolution(1920, 1080);

            subs.Dispose();

            Assert.That(quality, Is.EqualTo(new List<int> { 2 }));
            Assert.That(qualityNames, Is.EqualTo(new List<string?> { "High" }));
            Assert.That(widths, Is.EqualTo(new List<int> { 1920 }));
            Assert.That(heights, Is.EqualTo(new List<int> { 1080 }));
        }

        [Test]
        public void ObserveResolutionDimensions_RefreshRateOnlyChange_DoesNotEmit()
        {
            var resolutions = new List<DisplayResolution>();
            var widths = new List<int>();
            var heights = new List<int>();

            var subs = new DisposableBag();
            _service.ObserveResolution().Subscribe(resolutions.Add).AddTo(ref subs);
            _service.ObserveResolutionWidth().Subscribe(widths.Add).AddTo(ref subs);
            _service.ObserveResolutionHeight().Subscribe(heights.Add).AddTo(ref subs);

            var updated = new DisplayResolution(1280, 720, DisplayRefreshRate.FromHz(144));
            _service.SetResolution(updated);

            subs.Dispose();

            Assert.That(
                resolutions,
                Is.EqualTo(new List<DisplayResolution> { new DisplayResolution(1280, 720), updated })
            );
            Assert.That(widths, Is.EqualTo(new List<int> { 1280 }));
            Assert.That(heights, Is.EqualTo(new List<int> { 720 }));
        }

        [Test]
        public void ObserveQualityLevelName_EmptyQualityListAndDuplicateNames()
        {
            _display.QualityLevelNames = Array.Empty<string>();
            var emptyService = new GraphicsService(new NoopApplier(), _display);
            var emptyObserved = new List<string?>();
            using (emptyService.ObserveQualityLevelName().Subscribe(emptyObserved.Add))
            {
                emptyService.SetQualityLevel(0);
            }

            Assert.That(emptyObserved, Is.EqualTo(new List<string?> { null }));

            _display.QualityLevelNames = new[] { "Same", "Same", "Different" };
            _display.CurrentQualityLevel = 0;
            var dupService = new GraphicsService(new NoopApplier(), _display);
            var dupObserved = new List<string?>();
            using (dupService.ObserveQualityLevelName().Subscribe(dupObserved.Add))
            {
                dupService.SetQualityLevel(1);
                dupService.SetQualityLevel(2);
            }

            Assert.That(dupObserved, Is.EqualTo(new List<string?> { "Same", "Different" }));
        }

        [Test]
        public void ObserveMethods_ReentrantSetDuringReplay_DeliversUpdatedValueInOrder()
        {
            var qualityObserved = new List<int>();
            using var sub1 = _service
                .ObserveQualityLevel()
                .Subscribe(level =>
                {
                    qualityObserved.Add(level);
                    if (level == 1)
                    {
                        _service.SetQualityLevel(2);
                    }
                });

            Assert.That(qualityObserved, Is.EqualTo(new List<int> { 1, 2 }));

            var widthObserved = new List<int>();
            using var sub2 = _service
                .ObserveResolutionWidth()
                .Subscribe(width =>
                {
                    widthObserved.Add(width);
                    if (width == 1280)
                    {
                        _service.SetResolution(1920, 720);
                    }
                });

            Assert.That(widthObserved, Is.EqualTo(new List<int> { 1280, 1920 }));

            var nameObserved = new List<string?>();
            using var sub3 = _service
                .ObserveQualityLevelName()
                .Subscribe(name =>
                {
                    nameObserved.Add(name);
                    if (name == "High")
                    {
                        _service.SetQualityLevel(0);
                    }
                });

            Assert.That(nameObserved, Is.EqualTo(new List<string?> { "High", "Low" }));
        }

        [Test]
        public void ObserveMethods_TakeOneDuringReplay_UnsubscribesImmediately()
        {
            var frameRates = new List<int>();
            var widths = new List<int>();
            var qualityNames = new List<string?>();

            using var sub1 = _service.ObserveTargetFrameRate().Take(1).Subscribe(frameRates.Add);
            using var sub2 = _service.ObserveResolutionWidth().Take(1).Subscribe(widths.Add);
            using var sub3 = _service.ObserveQualityLevelName().Take(1).Subscribe(qualityNames.Add);

            _service.SetTargetFrameRate(120);
            _service.SetResolution(1920, 1080);
            _service.SetQualityLevel(2);

            Assert.That(frameRates, Is.EqualTo(new List<int> { 60 }));
            Assert.That(widths, Is.EqualTo(new List<int> { 1280 }));
            Assert.That(qualityNames, Is.EqualTo(new List<string?> { "Medium" }));
        }

        [Test]
        public void ObserveMethods_MultipleSubscribersDoubleDisposeAndBatchRefresh()
        {
            var first = new List<int>();
            var second = new List<int>();
            var sub1 = _service.ObserveTargetFrameRate().Subscribe(first.Add);
            var sub2 = _service.ObserveTargetFrameRate().Subscribe(second.Add);

            using (_service.BeginBatch())
            {
                _service.SetTargetFrameRate(90);
                _service.SetTargetFrameRate(120);
            }

            sub1.Dispose();
            sub1.Dispose();

            _display.CurrentTargetFrameRate = 144;
            _service.Refresh();

            sub2.Dispose();

            Assert.That(first, Is.EqualTo(new List<int> { 60, 120 }));
            Assert.That(second, Is.EqualTo(new List<int> { 60, 120, 144 }));
        }

        [Test]
        public void ObserveMethods_NullService_Throws()
        {
            IGraphicsService? nullService = null;
            Assert.That(() => nullService!.ObserveResolution(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullService!.ObserveResolutionWidth(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullService!.ObserveResolutionHeight(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullService!.ObserveFullScreenMode(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullService!.ObserveIsFullScreen(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullService!.ObserveQualityLevel(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullService!.ObserveQualityLevelName(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullService!.ObserveVSyncCount(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullService!.ObserveVSyncEnabled(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullService!.ObserveTargetFrameRate(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullService!.ObserveSettings(), Throws.TypeOf<ArgumentNullException>());
        }

        private sealed class NoopApplier : IGraphicsApplier
        {
            public void ApplyResolution(DisplayResolution resolution, DisplayFullScreenMode fullScreenMode) { }

            public void ApplyQualityLevel(int qualityLevel, bool applyExpensiveChanges = true) { }

            public void ApplyVSyncCount(int vSyncCount) { }

            public void ApplyTargetFrameRate(int targetFrameRate) { }
        }

        private sealed class StubDisplaySource : IGraphicsDisplaySource
        {
            public DisplayResolution CurrentResolution { get; set; } = new DisplayResolution(1280, 720);
            public DisplayFullScreenMode CurrentFullScreenMode { get; set; } = DisplayFullScreenMode.Windowed;
            public IReadOnlyList<DisplayResolution> AvailableResolutions { get; set; } =
                new[] { new DisplayResolution(1280, 720) };
            public IReadOnlyList<string> QualityLevelNames { get; set; } = new[] { "Low", "Medium", "High" };
            public int CurrentQualityLevel { get; set; } = 1;
            public int CurrentVSyncCount { get; set; }
            public int CurrentTargetFrameRate { get; set; } = 60;
        }
    }
}
