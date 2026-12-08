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
            Assert.That(_service.AvailableResolutions, Is.InstanceOf<System.Collections.IList>());
            var resList = (System.Collections.IList)_service.AvailableResolutions;
            Assert.That(resList.IsReadOnly, Is.True);
            Assert.Throws<NotSupportedException>(() => resList.Add(_service.Resolution));

            Assert.That(_service.QualityLevelNames, Is.Not.InstanceOf<List<string>>());
            Assert.That(_service.QualityLevelNames, Is.InstanceOf<System.Collections.IList>());
            var qualityList = (System.Collections.IList)_service.QualityLevelNames;
            Assert.That(qualityList.IsReadOnly, Is.True);
            Assert.Throws<NotSupportedException>(() => qualityList.Add("Ultra"));
        }

        [Test]
        public void SetMethods_UpdateAllSettingsAndRaiseEventsOncePerChange()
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

            _service.SetResolution(1920, 1080);
            _service.SetFullScreen(true);
            _service.SetQualityLevel(2);
            _service.SetVSyncCount(0);
            _service.SetTargetFrameRate(120);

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

            _service.SetQualityLevel(1);
            _service.SetVSyncCount(1);
            _service.SetTargetFrameRate(60);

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
                Throws
                    .TypeOf<ArgumentOutOfRangeException>()
                    .With.Property(nameof(ArgumentOutOfRangeException.ParamName))
                    .EqualTo("preferredFullScreenMode")
            );
        }

        [Test]
        public void Constructor_InvalidArguments_ThrowWithExpectedParamNames()
        {
            Assert.That(
                () => new GraphicsService(null!, _display),
                Throws
                    .TypeOf<ArgumentNullException>()
                    .With.Property(nameof(ArgumentNullException.ParamName))
                    .EqualTo("applier")
            );
            Assert.That(
                () => new GraphicsService(_applier, null!),
                Throws
                    .TypeOf<ArgumentNullException>()
                    .With.Property(nameof(ArgumentNullException.ParamName))
                    .EqualTo("displaySource")
            );
            Assert.That(
                () => new GraphicsService(_applier, _display, (DisplayFullScreenMode)99),
                Throws
                    .TypeOf<ArgumentOutOfRangeException>()
                    .With.Property(nameof(ArgumentOutOfRangeException.ParamName))
                    .EqualTo("preferredFullScreenMode")
            );

            var invalidResolutionDisplay = new FakeDisplaySource { CurrentResolution = default };
            Assert.That(
                () => new GraphicsService(_applier, invalidResolutionDisplay),
                Throws
                    .TypeOf<ArgumentOutOfRangeException>()
                    .With.Property(nameof(ArgumentOutOfRangeException.ParamName))
                    .EqualTo("displaySource")
            );

            var invalidModeDisplay = new FakeDisplaySource { CurrentFullScreenMode = (DisplayFullScreenMode)99 };
            Assert.That(
                () => new GraphicsService(_applier, invalidModeDisplay),
                Throws
                    .TypeOf<ArgumentOutOfRangeException>()
                    .With.Property(nameof(ArgumentOutOfRangeException.ParamName))
                    .EqualTo("displaySource")
            );
        }

        [Test]
        public void SingleSetMethods_WhenSettingSameValue_DoNotCallApplierOrRaiseEvents()
        {
            var fired = 0;
            _service.ResolutionChanged += _ => fired++;
            _service.FullScreenModeChanged += _ => fired++;
            _service.IsFullScreenChanged += _ => fired++;
            _service.QualityLevelChanged += _ => fired++;
            _service.VSyncCountChanged += _ => fired++;
            _service.VSyncEnabledChanged += _ => fired++;
            _service.TargetFrameRateChanged += _ => fired++;
            _service.SettingsChanged += _ => fired++;

            _service.SetResolution(_display.CurrentResolution);
            _service.SetResolution(_display.CurrentResolution, DisplayFullScreenMode.Windowed);
            _service.SetFullScreenMode(DisplayFullScreenMode.Windowed);
            _service.SetFullScreen(false);
            _service.SetQualityLevel(1);
            _service.SetVSyncCount(1);
            _service.SetVSyncEnabled(true);
            _service.SetTargetFrameRate(60);

            Assert.That(_applier.ResolutionCalls, Is.Empty);
            Assert.That(_applier.QualityCalls, Is.Empty);
            Assert.That(_applier.VSyncCalls, Is.Empty);
            Assert.That(_applier.FrameRateCalls, Is.Empty);
            Assert.That(fired, Is.EqualTo(0));
        }

        [Test]
        public void SingleSetMethods_WhenApplierThrows_KeepPreviousStateAndRaiseNoEvents()
        {
            var initialSnapshot = _service.CaptureSnapshot();
            var fired = 0;
            _service.SettingsChanged += _ => fired++;

            _applier.OnApplyResolution = (_, _) => throw new InvalidOperationException("Resolution failed.");
            _applier.OnApplyQualityLevel = (_, _) => throw new InvalidOperationException("Quality failed.");
            _applier.OnApplyVSyncCount = _ => throw new InvalidOperationException("VSync failed.");
            _applier.OnApplyTargetFrameRate = _ => throw new InvalidOperationException("FrameRate failed.");

            Assert.That(
                () => _service.SetResolution(new DisplayResolution(1920, 1080)),
                Throws.TypeOf<InvalidOperationException>()
            );
            Assert.That(
                () => _service.SetResolution(new DisplayResolution(1920, 1080), DisplayFullScreenMode.FullScreenWindow),
                Throws.TypeOf<InvalidOperationException>()
            );
            Assert.That(
                () => _service.SetFullScreenMode(DisplayFullScreenMode.FullScreenWindow),
                Throws.TypeOf<InvalidOperationException>()
            );
            Assert.That(() => _service.SetQualityLevel(2), Throws.TypeOf<InvalidOperationException>());
            Assert.That(() => _service.SetVSyncCount(0), Throws.TypeOf<InvalidOperationException>());
            Assert.That(() => _service.SetTargetFrameRate(144), Throws.TypeOf<InvalidOperationException>());

            Assert.That(_service.CaptureSnapshot(), Is.EqualTo(initialSnapshot));
            Assert.That(fired, Is.EqualTo(0));
        }

        [Test]
        public void SetResolution_DisplayResolutionAndMode_SingleCalls_HandleBothResolutionOnlyAndModeOnly()
        {
            var resCount = 0;
            var modeCount = 0;
            var fullScreenCount = 0;
            var snapshotCount = 0;

            _service.ResolutionChanged += _ => resCount++;
            _service.FullScreenModeChanged += _ => modeCount++;
            _service.IsFullScreenChanged += _ => fullScreenCount++;
            _service.SettingsChanged += _ => snapshotCount++;

            // 1. Resolution only
            var res1080 = new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(144));
            _service.SetResolution(res1080, DisplayFullScreenMode.Windowed);
            Assert.That(_applier.ResolutionCalls.Count, Is.EqualTo(1));
            Assert.That(resCount, Is.EqualTo(1));
            Assert.That(modeCount, Is.EqualTo(0));
            Assert.That(fullScreenCount, Is.EqualTo(0));
            Assert.That(snapshotCount, Is.EqualTo(1));

            // 2. Mode only
            _service.SetResolution(res1080, DisplayFullScreenMode.ExclusiveFullScreen);
            Assert.That(_applier.ResolutionCalls.Count, Is.EqualTo(2));
            Assert.That(resCount, Is.EqualTo(1));
            Assert.That(modeCount, Is.EqualTo(1));
            Assert.That(fullScreenCount, Is.EqualTo(1));
            Assert.That(snapshotCount, Is.EqualTo(2));

            // 3. Both changed
            var res1440 = new DisplayResolution(2560, 1440, DisplayRefreshRate.FromHz(60));
            _service.SetResolution(res1440, DisplayFullScreenMode.Windowed);
            Assert.That(_applier.ResolutionCalls.Count, Is.EqualTo(3));
            Assert.That(_applier.ResolutionCalls[2], Is.EqualTo((res1440, DisplayFullScreenMode.Windowed)));
            Assert.That(resCount, Is.EqualTo(2));
            Assert.That(modeCount, Is.EqualTo(2));
            Assert.That(fullScreenCount, Is.EqualTo(2));
            Assert.That(snapshotCount, Is.EqualTo(3));
        }

        [Test]
        public void SetResolution_DisplayResolutionAndMode_InsideBatch_AppliesOnceOnEndBatch()
        {
            var targetRes = new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(144));
            var snapshotCount = 0;
            _service.SettingsChanged += _ => snapshotCount++;

            using (_service.BeginBatch())
            {
                _service.SetResolution(new DisplayResolution(2560, 1440), DisplayFullScreenMode.MaximizedWindow);
                _service.SetResolution(targetRes, DisplayFullScreenMode.ExclusiveFullScreen);
                Assert.That(_applier.ResolutionCalls, Is.Empty);
                Assert.That(snapshotCount, Is.EqualTo(0));
            }

            Assert.That(_applier.ResolutionCalls.Count, Is.EqualTo(1));
            Assert.That(
                _applier.ResolutionCalls[0],
                Is.EqualTo((targetRes, DisplayFullScreenMode.ExclusiveFullScreen))
            );
            Assert.That(_service.Resolution, Is.EqualTo(targetRes));
            Assert.That(_service.FullScreenMode, Is.EqualTo(DisplayFullScreenMode.ExclusiveFullScreen));
            Assert.That(snapshotCount, Is.EqualTo(1));
        }

        [Test]
        public void BeginBatch_EmptyBatch_DoesNotCallApplierOrRaiseEvents()
        {
            var fired = 0;
            _service.SettingsChanged += _ => fired++;

            using (_service.BeginBatch()) { }

            Assert.That(_applier.ResolutionCalls, Is.Empty);
            Assert.That(_applier.QualityCalls, Is.Empty);
            Assert.That(_applier.VSyncCalls, Is.Empty);
            Assert.That(_applier.FrameRateCalls, Is.Empty);
            Assert.That(fired, Is.EqualTo(0));
        }

        [Test]
        public void ApplySnapshot_OnlyTargetFrameRateChanged_CallsOnlyApplyTargetFrameRate()
        {
            _service.SetTargetFrameRate(120);
            _applier.FrameRateCalls.Clear();

            var saved = _service.CaptureSnapshot();
            _service.ApplySnapshot(saved.WithTargetFrameRate(60));

            Assert.That(_service.TargetFrameRate, Is.EqualTo(60));
            Assert.That(_applier.FrameRateCalls, Is.EqualTo(new List<int> { 60 }));
            Assert.That(_applier.ResolutionCalls, Is.Empty);
            Assert.That(_applier.QualityCalls, Is.Empty);
            Assert.That(_applier.VSyncCalls, Is.Empty);
        }

        [Test]
        public void BeginBatch_RoundTripToOriginalValues_DoesNotCallApplierOrRaiseEvents()
        {
            var fired = 0;
            _service.ResolutionChanged += _ => fired++;
            _service.FullScreenModeChanged += _ => fired++;
            _service.QualityLevelChanged += _ => fired++;
            _service.VSyncCountChanged += _ => fired++;
            _service.TargetFrameRateChanged += _ => fired++;
            _service.SettingsChanged += _ => fired++;

            var initial = _service.CaptureSnapshot();
            using (_service.BeginBatch())
            {
                _service.SetResolution(1920, 1080);
                _service.SetResolution(initial.Resolution);
                _service.SetFullScreenMode(DisplayFullScreenMode.ExclusiveFullScreen);
                _service.SetFullScreenMode(initial.FullScreenMode);
                _service.SetQualityLevel(2);
                _service.SetQualityLevel(initial.QualityLevel);
                _service.SetVSyncCount(0);
                _service.SetVSyncCount(initial.VSyncCount);
                _service.SetTargetFrameRate(144);
                _service.SetTargetFrameRate(initial.TargetFrameRate);
            }

            Assert.That(_applier.ResolutionCalls, Is.Empty);
            Assert.That(_applier.QualityCalls, Is.Empty);
            Assert.That(_applier.VSyncCalls, Is.Empty);
            Assert.That(_applier.FrameRateCalls, Is.Empty);
            Assert.That(fired, Is.EqualTo(0));
        }

        [Test]
        public void BeginBatch_SetQualityLevelExpensiveTrueThenFalse_PreservesExpensiveTrue()
        {
            using (_service.BeginBatch())
            {
                _service.SetQualityLevel(2, applyExpensiveChanges: true);
                _service.SetQualityLevel(2, applyExpensiveChanges: false);
            }

            Assert.That(_applier.QualityCalls, Is.EqualTo(new[] { (2, true) }));
        }

        [Test]
        public void EndBatch_PartialFailure_RollsBackUnappliedItemsRaisesOnlyAppliedEventsAndAllowsSubsequentBatch()
        {
            var resolutionEvents = new List<DisplayResolution>();
            var qualityEvents = new List<int>();
            var vSyncEvents = new List<int>();
            var frameRateEvents = new List<int>();
            var snapshotEvents = new List<GraphicsSettingsSnapshot>();

            _service.ResolutionChanged += resolutionEvents.Add;
            _service.QualityLevelChanged += qualityEvents.Add;
            _service.VSyncCountChanged += vSyncEvents.Add;
            _service.TargetFrameRateChanged += frameRateEvents.Add;
            _service.SettingsChanged += snapshotEvents.Add;

            _applier.OnApplyQualityLevel = (_, _) => throw new InvalidOperationException("Quality apply failed.");

            Assert.That(
                () =>
                {
                    using (_service.BeginBatch())
                    {
                        _service.SetResolution(1920, 1080);
                        _service.SetQualityLevel(2);
                        _service.SetVSyncCount(0);
                        _service.SetTargetFrameRate(144);
                    }
                },
                Throws.TypeOf<InvalidOperationException>()
            );

            Assert.That(_service.Resolution, Is.EqualTo(new DisplayResolution(1920, 1080)));
            Assert.That(_service.QualityLevel, Is.EqualTo(1));
            Assert.That(_service.VSyncCount, Is.EqualTo(1));
            Assert.That(_service.TargetFrameRate, Is.EqualTo(60));

            Assert.That(resolutionEvents, Is.EqualTo(new[] { new DisplayResolution(1920, 1080) }));
            Assert.That(qualityEvents, Is.Empty);
            Assert.That(vSyncEvents, Is.Empty);
            Assert.That(frameRateEvents, Is.Empty);
            Assert.That(snapshotEvents.Count, Is.EqualTo(1));
            Assert.That(snapshotEvents[0].Resolution, Is.EqualTo(new DisplayResolution(1920, 1080)));
            Assert.That(snapshotEvents[0].QualityLevel, Is.EqualTo(1));

            // Subsequent batch works normally (batch depth was properly reset)
            _applier.OnApplyQualityLevel = null;
            using (_service.BeginBatch())
            {
                _service.SetQualityLevel(2);
                _service.SetTargetFrameRate(120);
            }

            Assert.That(_service.QualityLevel, Is.EqualTo(2));
            Assert.That(_service.TargetFrameRate, Is.EqualTo(120));
            Assert.That(qualityEvents, Is.EqualTo(new List<int> { 2 }));
            Assert.That(frameRateEvents, Is.EqualTo(new List<int> { 120 }));
            Assert.That(snapshotEvents.Count, Is.EqualTo(2));
        }

        [Test]
        public void Refresh_InsideBatch_ThrowsInvalidOperationException()
        {
            using (_service.BeginBatch())
            {
                Assert.That(() => _service.Refresh(), Throws.TypeOf<InvalidOperationException>());
            }
        }

        [Test]
        public void Refresh_UpdatesAllFieldsAndListsAndRaisesAllDiffEvents()
        {
            var resolutionEvents = new List<DisplayResolution>();
            var modeEvents = new List<DisplayFullScreenMode>();
            var fullScreenEvents = new List<bool>();
            var qualityEvents = new List<int>();
            var vSyncCountEvents = new List<int>();
            var vSyncEnabledEvents = new List<bool>();
            var frameRateEvents = new List<int>();
            var snapshotEvents = new List<GraphicsSettingsSnapshot>();

            _service.ResolutionChanged += resolutionEvents.Add;
            _service.FullScreenModeChanged += modeEvents.Add;
            _service.IsFullScreenChanged += fullScreenEvents.Add;
            _service.QualityLevelChanged += qualityEvents.Add;
            _service.VSyncCountChanged += vSyncCountEvents.Add;
            _service.VSyncEnabledChanged += vSyncEnabledEvents.Add;
            _service.TargetFrameRateChanged += frameRateEvents.Add;
            _service.SettingsChanged += snapshotEvents.Add;

            var nextRes = new DisplayResolution(3840, 2160, DisplayRefreshRate.FromHz(120));
            _display.CurrentResolution = nextRes;
            _display.CurrentFullScreenMode = DisplayFullScreenMode.ExclusiveFullScreen;
            _display.AvailableResolutions = new[] { nextRes };
            _display.QualityLevelNames = new[] { "VeryLow", "Low", "Medium", "Ultra" };
            _display.CurrentQualityLevel = 3;
            _display.CurrentVSyncCount = 0;
            _display.CurrentTargetFrameRate = 240;

            _service.Refresh();

            Assert.That(_service.Resolution, Is.EqualTo(nextRes));
            Assert.That(_service.FullScreenMode, Is.EqualTo(DisplayFullScreenMode.ExclusiveFullScreen));
            Assert.That(_service.IsFullScreen, Is.True);
            Assert.That(_service.AvailableResolutions, Is.EqualTo(new[] { nextRes }));
            Assert.That(
                _service.QualityLevelNames,
                Is.EqualTo(new List<string> { "VeryLow", "Low", "Medium", "Ultra" })
            );
            Assert.That(_service.QualityLevel, Is.EqualTo(3));
            Assert.That(_service.QualityLevelName, Is.EqualTo("Ultra"));
            Assert.That(_service.VSyncCount, Is.EqualTo(0));
            Assert.That(_service.VSyncEnabled, Is.False);
            Assert.That(_service.TargetFrameRate, Is.EqualTo(240));

            Assert.That(resolutionEvents, Is.EqualTo(new[] { nextRes }));
            Assert.That(modeEvents, Is.EqualTo(new[] { DisplayFullScreenMode.ExclusiveFullScreen }));
            Assert.That(fullScreenEvents, Is.EqualTo(new List<bool> { true }));
            Assert.That(qualityEvents, Is.EqualTo(new List<int> { 3 }));
            Assert.That(vSyncCountEvents, Is.EqualTo(new List<int> { 0 }));
            Assert.That(vSyncEnabledEvents, Is.EqualTo(new List<bool> { false }));
            Assert.That(frameRateEvents, Is.EqualTo(new List<int> { 240 }));
            Assert.That(snapshotEvents.Count, Is.EqualTo(1));
        }

        [Test]
        public void Refresh_WhenNothingChanged_RaisesNoEvents()
        {
            var fired = 0;
            _service.SettingsChanged += _ => fired++;

            _service.Refresh();

            Assert.That(fired, Is.EqualTo(0));
            Assert.That(_applier.ResolutionCalls, Is.Empty);
        }

        [Test]
        public void Refresh_WhenDisplaySourceReturnsInvalidValues_ThrowsInvalidOperationException()
        {
            var before = _service.CaptureSnapshot();

            _display.CurrentResolution = default;
            Assert.That(() => _service.Refresh(), Throws.TypeOf<InvalidOperationException>());
            Assert.That(_service.CaptureSnapshot(), Is.EqualTo(before));

            _display.CurrentResolution = before.Resolution;
            _display.CurrentFullScreenMode = (DisplayFullScreenMode)99;
            Assert.That(() => _service.Refresh(), Throws.TypeOf<InvalidOperationException>());
            Assert.That(_service.CaptureSnapshot(), Is.EqualTo(before));
        }

        [Test]
        public void SetVSyncEnabled_SetFullScreenFalse_AndPreferredFullScreenMode_WorkAsExpected()
        {
            var service = new GraphicsService(_applier, _display, DisplayFullScreenMode.ExclusiveFullScreen);
            Assert.That(
                ((IGraphicsService)service).PreferredFullScreenMode,
                Is.EqualTo(DisplayFullScreenMode.ExclusiveFullScreen)
            );

            service.SetFullScreen(true);
            Assert.That(service.FullScreenMode, Is.EqualTo(DisplayFullScreenMode.ExclusiveFullScreen));
            Assert.That(service.IsFullScreen, Is.True);

            service.SetFullScreen(false);
            Assert.That(service.FullScreenMode, Is.EqualTo(DisplayFullScreenMode.Windowed));
            Assert.That(service.IsFullScreen, Is.False);

            service.SetVSyncEnabled(false);
            Assert.That(service.VSyncCount, Is.EqualTo(0));
            Assert.That(service.VSyncEnabled, Is.False);

            service.SetVSyncEnabled(true);
            Assert.That(service.VSyncCount, Is.EqualTo(1));
            Assert.That(service.VSyncEnabled, Is.True);
        }

        [Test]
        public void SwitchingBetweenFullScreenModes_DoesNotRaiseIsFullScreenChanged()
        {
            _service.SetFullScreenMode(DisplayFullScreenMode.FullScreenWindow);

            var modeEvents = new List<DisplayFullScreenMode>();
            var isFullScreenCount = 0;
            _service.FullScreenModeChanged += modeEvents.Add;
            _service.IsFullScreenChanged += _ => isFullScreenCount++;

            _service.SetFullScreenMode(DisplayFullScreenMode.ExclusiveFullScreen);
            _service.SetFullScreenMode(DisplayFullScreenMode.FullScreenWindow);

            Assert.That(
                modeEvents,
                Is.EqualTo(new[] { DisplayFullScreenMode.ExclusiveFullScreen, DisplayFullScreenMode.FullScreenWindow })
            );
            Assert.That(isFullScreenCount, Is.EqualTo(0));
        }

        [Test]
        public void ChangingVSyncCountBetweenPositiveValues_DoesNotRaiseVSyncEnabledChanged()
        {
            var countEvents = new List<int>();
            var enabledEvents = 0;
            _service.VSyncCountChanged += countEvents.Add;
            _service.VSyncEnabledChanged += _ => enabledEvents++;

            _service.SetVSyncCount(2);

            Assert.That(_service.VSyncCount, Is.EqualTo(2));
            Assert.That(_service.VSyncEnabled, Is.True);
            Assert.That(countEvents, Is.EqualTo(new List<int> { 2 }));
            Assert.That(enabledEvents, Is.EqualTo(0));
        }

        [Test]
        public void QualityLevelNames_WhenEmpty_ReturnsZeroNullNameAndSetQualityLevelIsNoOp()
        {
            _display.QualityLevelNames = Array.Empty<string>();
            _display.CurrentQualityLevel = 2;
            var service = new GraphicsService(_applier, _display);

            var fired = 0;
            service.QualityLevelChanged += _ => fired++;
            service.SettingsChanged += _ => fired++;

            Assert.That(service.QualityLevel, Is.EqualTo(0));
            Assert.That(service.QualityLevelName, Is.Null);

            service.SetQualityLevel(1);
            Assert.That(service.QualityLevel, Is.EqualTo(0));
            Assert.That(_applier.QualityCalls, Is.Empty);
            Assert.That(fired, Is.EqualTo(0));
        }

        [Test]
        public void QualityLevelByName_HandlesNullEmptyAndCaseSensitivity()
        {
            Assert.That(_service.TrySetQualityLevel(null), Is.False);
            Assert.That(_service.TrySetQualityLevel("medium"), Is.False);
            Assert.That(_service.TrySetQualityLevel(string.Empty), Is.False);

            Assert.That(() => _service.SetQualityLevel((string)null!), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => _service.SetQualityLevel(string.Empty), Throws.TypeOf<ArgumentException>());
            Assert.That(() => _service.SetQualityLevel("medium"), Throws.TypeOf<ArgumentException>());

            // When QualityLevelNames includes an empty string entry
            _display.QualityLevelNames = new[] { "Low", string.Empty, "High" };
            _display.CurrentQualityLevel = 0;
            var serviceWithEmptyName = new GraphicsService(_applier, _display);

            Assert.That(serviceWithEmptyName.TrySetQualityLevel(string.Empty), Is.True);
            Assert.That(serviceWithEmptyName.QualityLevel, Is.EqualTo(1));
            Assert.That(serviceWithEmptyName.QualityLevelName, Is.EqualTo(string.Empty));
        }

        [TestCase(-2)]
        [TestCase(-1)]
        [TestCase(0)]
        public void SetTargetFrameRate_ZeroOrNegative_NormalizesToUnlimited(int inputFrameRate)
        {
            _service.SetTargetFrameRate(inputFrameRate);

            Assert.That(_service.TargetFrameRate, Is.EqualTo(GraphicsService.UnlimitedFrameRate));
            Assert.That(_applier.FrameRateCalls, Is.EqualTo(new[] { GraphicsService.UnlimitedFrameRate }));
        }

        [Test]
        public void EventReentrancy_CallingSetFullScreenModeFromResolutionChanged_PreservesFifoOrder()
        {
            var log = new List<string>();
            var reentered = false;

            _service.ResolutionChanged += r =>
            {
                log.Add($"ResolutionChanged:{r}");
                if (!reentered)
                {
                    reentered = true;
                    _service.SetFullScreenMode(DisplayFullScreenMode.FullScreenWindow);
                }
            };
            _service.FullScreenModeChanged += m => log.Add($"FullScreenModeChanged:{m}");
            _service.IsFullScreenChanged += f => log.Add($"IsFullScreenChanged:{f}");
            _service.SettingsChanged += s => log.Add($"SettingsChanged:{s.Resolution}|{s.FullScreenMode}");

            _service.SetResolution(1920, 1080);

            Assert.That(
                log,
                Is.EqualTo(
                    new List<string>
                    {
                        "ResolutionChanged:1920x1080",
                        "SettingsChanged:1920x1080|Windowed",
                        "FullScreenModeChanged:FullScreenWindow",
                        "IsFullScreenChanged:True",
                        "SettingsChanged:1920x1080|FullScreenWindow",
                    }
                )
            );
        }

        internal sealed class FakeApplier : IGraphicsApplier
        {
            public List<(DisplayResolution Resolution, DisplayFullScreenMode Mode)> ResolutionCalls { get; } = new();
            public List<(int Level, bool Expensive)> QualityCalls { get; } = new();
            public List<int> VSyncCalls { get; } = new();
            public List<int> FrameRateCalls { get; } = new();

            public Action<DisplayResolution, DisplayFullScreenMode>? OnApplyResolution { get; set; }
            public Action<int, bool>? OnApplyQualityLevel { get; set; }
            public Action<int>? OnApplyVSyncCount { get; set; }
            public Action<int>? OnApplyTargetFrameRate { get; set; }

            public void ApplyResolution(DisplayResolution resolution, DisplayFullScreenMode fullScreenMode)
            {
                OnApplyResolution?.Invoke(resolution, fullScreenMode);
                ResolutionCalls.Add((resolution, fullScreenMode));
            }

            public void ApplyQualityLevel(int qualityLevel, bool applyExpensiveChanges = true)
            {
                OnApplyQualityLevel?.Invoke(qualityLevel, applyExpensiveChanges);
                QualityCalls.Add((qualityLevel, applyExpensiveChanges));
            }

            public void ApplyVSyncCount(int vSyncCount)
            {
                OnApplyVSyncCount?.Invoke(vSyncCount);
                VSyncCalls.Add(vSyncCount);
            }

            public void ApplyTargetFrameRate(int targetFrameRate)
            {
                OnApplyTargetFrameRate?.Invoke(targetFrameRate);
                FrameRateCalls.Add(targetFrameRate);
            }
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
