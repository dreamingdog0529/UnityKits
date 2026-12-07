using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace UnityKits.Graphics.Tests
{
    public sealed class GraphicsServiceTests
    {
        private FakeApplier _applier = null!;
        private FakeDisplaySource _display = null!;
        private GraphicsService _service = null!;

        [SetUp]
        public void SetUp()
        {
            _applier = new FakeApplier();
            _display = new FakeDisplaySource
            {
                CurrentResolution = new DisplayResolution(1280, 720, DisplayRefreshRate.FromHz(60)),
                CurrentFullScreenMode = DisplayFullScreenMode.Windowed,
                AvailableResolutions = new[]
                {
                    new DisplayResolution(2560, 1440, DisplayRefreshRate.FromHz(60)),
                    new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(60)),
                    new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(144)),
                    new DisplayResolution(1280, 720, DisplayRefreshRate.FromHz(60)),
                },
                QualityLevelNames = new[] { "Low", "Medium", "High" },
                CurrentQualityLevel = 1,
                CurrentVSyncCount = 1,
                CurrentTargetFrameRate = 60,
            };
            _service = new GraphicsService(_applier, _display);
        }

        [Test]
        public void Constructor_ReadsInitialStateWithoutCallingApplier()
        {
            Assert.That(
                _service.Resolution,
                Is.EqualTo(new DisplayResolution(1280, 720, DisplayRefreshRate.FromHz(60)))
            );
            Assert.That(_service.ResolutionWidth, Is.EqualTo(1280));
            Assert.That(_service.ResolutionHeight, Is.EqualTo(720));
            Assert.That(_service.FullScreenMode, Is.EqualTo(DisplayFullScreenMode.Windowed));
            Assert.That(_service.IsFullScreen, Is.False);
            Assert.That(_service.QualityLevel, Is.EqualTo(1));
            Assert.That(_service.QualityLevelName, Is.EqualTo("Medium"));
            Assert.That(_service.VSyncCount, Is.EqualTo(1));
            Assert.That(_service.VSyncEnabled, Is.True);
            Assert.That(_service.TargetFrameRate, Is.EqualTo(60));

            Assert.That(_applier.ResolutionCalls, Is.Empty);
            Assert.That(_applier.QualityCalls, Is.Empty);
            Assert.That(_applier.VSyncCalls, Is.Empty);
            Assert.That(_applier.FrameRateCalls, Is.Empty);
        }

        [Test]
        public void AvailableResolutions_DeduplicatedKeepingHighestRefreshRateAndSortedAscending()
        {
            Assert.That(_service.AvailableResolutions.Count, Is.EqualTo(3));
            Assert.That(
                _service.AvailableResolutions[0],
                Is.EqualTo(new DisplayResolution(1280, 720, DisplayRefreshRate.FromHz(60)))
            );
            Assert.That(
                _service.AvailableResolutions[1],
                Is.EqualTo(new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(144)))
            );
            Assert.That(
                _service.AvailableResolutions[2],
                Is.EqualTo(new DisplayResolution(2560, 1440, DisplayRefreshRate.FromHz(60)))
            );
        }

        [Test]
        public void AvailableResolutions_WhenEmpty_FallsBackToCurrentResolution()
        {
            _display.AvailableResolutions = Array.Empty<DisplayResolution>();
            var service = new GraphicsService(_applier, _display);

            Assert.That(service.AvailableResolutions, Is.EqualTo(new[] { _display.CurrentResolution }));
        }

        [Test]
        public void ReturnedLists_CannotBeMutated()
        {
            Assert.That(_service.AvailableResolutions, Is.Not.InstanceOf<List<DisplayResolution>>());
            if (_service.AvailableResolutions is System.Collections.IList resList)
            {
                Assert.Throws<NotSupportedException>(() => resList.Add(_service.Resolution));
            }

            Assert.That(_service.QualityLevelNames, Is.Not.InstanceOf<List<string>>());
            if (_service.QualityLevelNames is System.Collections.IList qualityList)
            {
                Assert.Throws<NotSupportedException>(() => qualityList.Add("Ultra"));
            }
        }

        [Test]
        public void FluentChaining_UpdatesAllSettingsAndRaisesEventsOncePerChange()
        {
            var resolutionEvents = new List<DisplayResolution>();
            var modeEvents = new List<DisplayFullScreenMode>();
            var fullScreenEvents = new List<bool>();
            var qualityEvents = new List<int>();
            var vSyncCountEvents = new List<int>();
            var vSyncEnabledEvents = new List<bool>();
            var fpsEvents = new List<int>();
            var snapshotEvents = new List<GraphicsSettingsSnapshot>();

            _service.ResolutionChanged += resolutionEvents.Add;
            _service.FullScreenModeChanged += modeEvents.Add;
            _service.IsFullScreenChanged += fullScreenEvents.Add;
            _service.QualityLevelChanged += qualityEvents.Add;
            _service.VSyncCountChanged += vSyncCountEvents.Add;
            _service.VSyncEnabledChanged += vSyncEnabledEvents.Add;
            _service.TargetFrameRateChanged += fpsEvents.Add;
            _service.SettingsChanged += snapshotEvents.Add;

            var returned = _service
                .SetResolution(1920, 1080)
                .SetFullScreen(true)
                .SetQualityLevel(2)
                .SetVSyncCount(0)
                .SetTargetFrameRate(120);

            Assert.That(returned, Is.SameAs(_service));
            Assert.That(resolutionEvents, Is.EqualTo(new[] { new DisplayResolution(1920, 1080) }));
            Assert.That(modeEvents, Is.EqualTo(new[] { DisplayFullScreenMode.FullScreenWindow }));
            Assert.That(fullScreenEvents, Is.EqualTo(new List<bool> { true }));
            Assert.That(qualityEvents, Is.EqualTo(new List<int> { 2 }));
            Assert.That(vSyncCountEvents, Is.EqualTo(new List<int> { 0 }));
            Assert.That(vSyncEnabledEvents, Is.EqualTo(new List<bool> { false }));
            Assert.That(fpsEvents, Is.EqualTo(new List<int> { 120 }));
            Assert.That(snapshotEvents.Count, Is.EqualTo(5));
        }

        [Test]
        public void SetResolutionWithMode_AppliesOnceAndRaisesAllRelevantEvents()
        {
            var resCount = 0;
            var modeCount = 0;
            var fullScreenCount = 0;
            var snapshotCount = 0;

            _service.ResolutionChanged += _ => resCount++;
            _service.FullScreenModeChanged += _ => modeCount++;
            _service.IsFullScreenChanged += _ => fullScreenCount++;
            _service.SettingsChanged += _ => snapshotCount++;

            _service.SetResolution(1920, 1080, DisplayFullScreenMode.ExclusiveFullScreen);

            Assert.That(_applier.ResolutionCalls.Count, Is.EqualTo(1));
            Assert.That(
                _applier.ResolutionCalls[0],
                Is.EqualTo((new DisplayResolution(1920, 1080), DisplayFullScreenMode.ExclusiveFullScreen))
            );
            Assert.That(resCount, Is.EqualTo(1));
            Assert.That(modeCount, Is.EqualTo(1));
            Assert.That(fullScreenCount, Is.EqualTo(1));
            Assert.That(snapshotCount, Is.EqualTo(1));
        }

        [Test]
        public void SettingSameValue_DoesNotRaiseDuplicateEvents()
        {
            var fired = 0;
            _service.QualityLevelChanged += _ => fired++;
            _service.VSyncCountChanged += _ => fired++;
            _service.TargetFrameRateChanged += _ => fired++;
            _service.SettingsChanged += _ => fired++;

            _service.SetQualityLevel(1).SetVSyncCount(1).SetTargetFrameRate(60);

            Assert.That(fired, Is.EqualTo(0));
        }

        [Test]
        public void SetQualityLevel_ByIndexAndName_ClampsAndValidates()
        {
            _service.SetQualityLevel(99, applyExpensiveChanges: false);
            Assert.That(_service.QualityLevel, Is.EqualTo(2));
            Assert.That(_service.QualityLevelName, Is.EqualTo("High"));
            Assert.That(_applier.QualityCalls[^1], Is.EqualTo((2, false)));

            _service.SetQualityLevel(-10);
            Assert.That(_service.QualityLevel, Is.EqualTo(0));
            Assert.That(_service.QualityLevelName, Is.EqualTo("Low"));

            _service.SetQualityLevel("Medium");
            Assert.That(_service.QualityLevel, Is.EqualTo(1));

            Assert.That(_service.TrySetQualityLevel("NonExistent"), Is.False);
            Assert.That(() => _service.SetQualityLevel("NonExistent"), Throws.TypeOf<ArgumentException>());
        }

        [Test]
        public void SetVSyncCount_ClampsBetweenZeroAndFour()
        {
            _service.SetVSyncCount(10);
            Assert.That(_service.VSyncCount, Is.EqualTo(4));
            Assert.That(_service.VSyncEnabled, Is.True);

            _service.SetVSyncCount(-3);
            Assert.That(_service.VSyncCount, Is.EqualTo(0));
            Assert.That(_service.VSyncEnabled, Is.False);
        }

        [Test]
        public void SetTargetFrameRate_BelowMinusOne_NormalizesToUnlimited()
        {
            _service.SetTargetFrameRate(-30);
            Assert.That(_service.TargetFrameRate, Is.EqualTo(GraphicsService.UnlimitedFrameRate));
            Assert.That(_applier.FrameRateCalls, Is.EqualTo(new[] { -1 }));
        }

        [Test]
        public void BeginBatch_CoalescesApplierCallsAndEventsAndSupportsNesting()
        {
            var snapshotEvents = 0;
            _service.SettingsChanged += _ => snapshotEvents++;

            using (var outer = _service.BeginBatch())
            {
                _service.SetResolution(1920, 1080);
                using (_service.BeginBatch())
                {
                    _service.SetFullScreen(true);
                    _service.SetQualityLevel(2, applyExpensiveChanges: false);
                    _service.SetQualityLevel(2, applyExpensiveChanges: true);
                }

                // Still inside outer batch — nothing applied yet
                Assert.That(_applier.ResolutionCalls, Is.Empty);
                Assert.That(_applier.QualityCalls, Is.Empty);
                Assert.That(snapshotEvents, Is.EqualTo(0));

                outer.Dispose();
                outer.Dispose(); // Idempotent
            }

            Assert.That(_applier.ResolutionCalls.Count, Is.EqualTo(1));
            Assert.That(
                _applier.ResolutionCalls[0],
                Is.EqualTo((new DisplayResolution(1920, 1080), DisplayFullScreenMode.FullScreenWindow))
            );
            Assert.That(_applier.QualityCalls, Is.EqualTo(new[] { (2, true) }));
            Assert.That(_applier.VSyncCalls, Is.Empty);
            Assert.That(_applier.FrameRateCalls, Is.Empty);
            Assert.That(snapshotEvents, Is.EqualTo(1));
        }

        [Test]
        public void ApplySnapshot_AppliesAllCategoriesWithSingleResolutionCall()
        {
            var snapshotEvents = 0;
            _service.SettingsChanged += _ => snapshotEvents++;

            var target = _service
                .CaptureSnapshot()
                .WithResolution(2560, 1440)
                .WithFullScreenMode(DisplayFullScreenMode.FullScreenWindow)
                .WithQualityLevel(2)
                .WithVSyncCount(2)
                .WithTargetFrameRate(144);

            _service.ApplySnapshot(target);

            Assert.That(_service.CaptureSnapshot(), Is.EqualTo(target));
            Assert.That(_applier.ResolutionCalls.Count, Is.EqualTo(1));
            Assert.That(_applier.QualityCalls.Count, Is.EqualTo(1));
            Assert.That(_applier.VSyncCalls, Is.EqualTo(new List<int> { 2 }));
            Assert.That(_applier.FrameRateCalls, Is.EqualTo(new List<int> { 144 }));
            Assert.That(snapshotEvents, Is.EqualTo(1));
        }

        [Test]
        public void Refresh_SyncsFromDisplaySourceWithoutCallingApplierAndRaisesDiffEvents()
        {
            DisplayResolution? observedResolution = null;
            DisplayFullScreenMode? observedMode = null;
            var snapshotEvents = 0;

            _service.ResolutionChanged += r => observedResolution = r;
            _service.FullScreenModeChanged += m => observedMode = m;
            _service.SettingsChanged += _ => snapshotEvents++;

            _display.CurrentResolution = new DisplayResolution(2560, 1440, DisplayRefreshRate.FromHz(144));
            _display.CurrentFullScreenMode = DisplayFullScreenMode.MaximizedWindow;

            _service.Refresh();

            Assert.That(_service.Resolution, Is.EqualTo(_display.CurrentResolution));
            Assert.That(_service.FullScreenMode, Is.EqualTo(DisplayFullScreenMode.MaximizedWindow));
            Assert.That(observedResolution, Is.EqualTo(_display.CurrentResolution));
            Assert.That(observedMode, Is.EqualTo(DisplayFullScreenMode.MaximizedWindow));
            Assert.That(snapshotEvents, Is.EqualTo(1));
            Assert.That(_applier.ResolutionCalls, Is.Empty);
        }

        [Test]
        public void PreferredFullScreenMode_Windowed_Throws()
        {
            Assert.That(
                () => new GraphicsService(_applier, _display, DisplayFullScreenMode.Windowed),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
        }

        internal sealed class FakeApplier : IGraphicsApplier
        {
            public List<(DisplayResolution Resolution, DisplayFullScreenMode Mode)> ResolutionCalls { get; } = new();
            public List<(int Level, bool Expensive)> QualityCalls { get; } = new();
            public List<int> VSyncCalls { get; } = new();
            public List<int> FrameRateCalls { get; } = new();

            public void ApplyResolution(DisplayResolution resolution, DisplayFullScreenMode fullScreenMode) =>
                ResolutionCalls.Add((resolution, fullScreenMode));

            public void ApplyQualityLevel(int qualityLevel, bool applyExpensiveChanges = true) =>
                QualityCalls.Add((qualityLevel, applyExpensiveChanges));

            public void ApplyVSyncCount(int vSyncCount) => VSyncCalls.Add(vSyncCount);

            public void ApplyTargetFrameRate(int targetFrameRate) => FrameRateCalls.Add(targetFrameRate);
        }

        internal sealed class FakeDisplaySource : IGraphicsDisplaySource
        {
            public DisplayResolution CurrentResolution { get; set; } = new DisplayResolution(1280, 720);
            public DisplayFullScreenMode CurrentFullScreenMode { get; set; } = DisplayFullScreenMode.Windowed;
            public IReadOnlyList<DisplayResolution> AvailableResolutions { get; set; } =
                new[] { new DisplayResolution(1280, 720) };
            public IReadOnlyList<string> QualityLevelNames { get; set; } = new[] { "Low", "High" };
            public int CurrentQualityLevel { get; set; }
            public int CurrentVSyncCount { get; set; }
            public int CurrentTargetFrameRate { get; set; } = -1;
        }
    }
}
