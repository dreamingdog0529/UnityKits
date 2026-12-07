using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;

namespace UnityKits.Graphics.R3.Tests
{
    public sealed class GraphicsR3ExtensionsTests
    {
        private GraphicsService _service = null!;

        [SetUp]
        public void SetUp()
        {
            _service = new GraphicsService(new NoopApplier(), new StubDisplaySource());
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
            _service.ObserveVSyncCount().Subscribe(vSyncCounts.Add).AddTo(ref subs);
            _service.ObserveVSyncEnabled().Subscribe(vSyncEnableds.Add).AddTo(ref subs);
            _service.ObserveTargetFrameRate().Subscribe(frameRates.Add).AddTo(ref subs);
            _service.ObserveSettings().Subscribe(snapshots.Add).AddTo(ref subs);

            _service.SetResolution(1280, 960); // Only height changes
            _service.SetResolution(1920, 960); // Only width changes
            _service.SetFullScreen(true);
            _service.SetQualityLevel(2);
            _service.SetVSyncCount(2);
            _service.SetTargetFrameRate(144);

            subs.Dispose();

            // Changes after Dispose must not be received
            _service.SetResolution(2560, 1440);
            _service.SetFullScreen(false);
            _service.SetQualityLevel(0);
            _service.SetVSyncEnabled(false);
            _service.SetTargetFrameRate(30);

            Assert.That(resolutions.Count, Is.EqualTo(3));
            Assert.That(widths, Is.EqualTo(new List<int> { 1280, 1920 }));
            Assert.That(heights, Is.EqualTo(new List<int> { 720, 960 }));
            Assert.That(
                modes,
                Is.EqualTo(new[] { DisplayFullScreenMode.Windowed, DisplayFullScreenMode.FullScreenWindow })
            );
            Assert.That(fullScreens, Is.EqualTo(new List<bool> { false, true }));
            Assert.That(qualities, Is.EqualTo(new List<int> { 1, 2 }));
            Assert.That(vSyncCounts, Is.EqualTo(new List<int> { 0, 2 }));
            Assert.That(vSyncEnableds, Is.EqualTo(new List<bool> { false, true }));
            Assert.That(frameRates, Is.EqualTo(new List<int> { 60, 144 }));
            Assert.That(snapshots.Count, Is.EqualTo(7));
        }

        [Test]
        public void ObserveMethods_ReplayCurrentFalse_SkipsInitialValue()
        {
            var received = new List<int>();
            using var sub = _service.ObserveQualityLevel(replayCurrent: false).Subscribe(received.Add);

            Assert.That(received, Is.Empty);

            _service.SetQualityLevel(2);
            Assert.That(received, Is.EqualTo(new List<int> { 2 }));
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
            public DisplayResolution CurrentResolution => new DisplayResolution(1280, 720);
            public DisplayFullScreenMode CurrentFullScreenMode => DisplayFullScreenMode.Windowed;
            public IReadOnlyList<DisplayResolution> AvailableResolutions => new[] { CurrentResolution };
            public IReadOnlyList<string> QualityLevelNames => new[] { "Low", "Medium", "High" };
            public int CurrentQualityLevel => 1;
            public int CurrentVSyncCount => 0;
            public int CurrentTargetFrameRate => 60;
        }
    }
}
