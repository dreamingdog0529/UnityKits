using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Graphics;

namespace UnityKits.Graphics.Tests
{
    /// <summary>
    /// グラフィック設定サービスのテスト。適用部分はフェイクに差し替え、保持する値と適用内容を検証する。
    /// 実際の画面への適用（解像度の切り替わり等）はヘッドレスでは観測できないため、ここでは検証しない。
    /// </summary>
    public sealed class GraphicsServiceTests
    {
        private FakeApplier _applier = new();
        private GraphicsService _service = null!;

        [SetUp]
        public void SetUp()
        {
            _applier = new FakeApplier();
            _service = new GraphicsService(_applier);
        }

        [TearDown]
        public void TearDown()
        {
            _service.Dispose();
        }

        [Test]
        public void InitialState_ReflectsCurrentRuntimeSettings()
        {
            Assert.That(_service.ResolutionWidth.CurrentValue, Is.EqualTo(Screen.width));
            Assert.That(_service.ResolutionHeight.CurrentValue, Is.EqualTo(Screen.height));
            Assert.That(_service.IsFullScreen.CurrentValue, Is.EqualTo(Screen.fullScreen));
            Assert.That(
                _service.QualityLevel.CurrentValue,
                Is.EqualTo(QualitySettings.GetQualityLevel())
            );
            Assert.That(
                _service.VSyncEnabled.CurrentValue,
                Is.EqualTo(QualitySettings.vSyncCount > 0)
            );
            Assert.That(
                _service.TargetFrameRate.CurrentValue,
                Is.EqualTo(Application.targetFrameRate)
            );
            Assert.That(_applier.ResolutionCalls, Is.Empty, "生成時点では適用しない");
            Assert.That(_applier.QualityCalls, Is.Empty);
        }

        [Test]
        public void AvailableResolutions_AreDeduplicatedSortedAndContainCurrent()
        {
            var resolutions = _service.AvailableResolutions;
            Assert.That(resolutions, Is.Not.Empty);

            var seen = new HashSet<(int, int)>();
            long previousArea = -1;
            foreach (var resolution in resolutions)
            {
                Assert.That(
                    seen.Add((resolution.width, resolution.height)),
                    Is.True,
                    "幅×高さで重複しない"
                );
                var area = (long)resolution.width * resolution.height;
                Assert.That(area, Is.GreaterThanOrEqualTo(previousArea), "小さい順に並ぶ");
                previousArea = area;
            }

            var current = Screen.currentResolution;
            Assert.That(seen, Contains.Item((current.width, current.height)), "現在の解像度を含む");
        }

        [Test]
        public void QualityLevelNames_MatchQualitySettings()
        {
            Assert.That(_service.QualityLevelNames, Is.EqualTo(QualitySettings.names));
        }

        [Test]
        public void SetResolution_UpdatesStateAndAppliesWithCurrentDisplayMode()
        {
            var fullScreen = _service.IsFullScreen.CurrentValue;

            _service.SetResolution(1280, 720);

            Assert.That(_service.ResolutionWidth.CurrentValue, Is.EqualTo(1280));
            Assert.That(_service.ResolutionHeight.CurrentValue, Is.EqualTo(720));
            Assert.That(_applier.ResolutionCalls, Is.EqualTo(new[] { (1280, 720, fullScreen) }));
        }

        [Test]
        public void SetResolution_NonPositive_Throws()
        {
            Assert.That(
                () => _service.SetResolution(0, 720),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                () => _service.SetResolution(1280, -1),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(_applier.ResolutionCalls, Is.Empty);
        }

        [Test]
        public void SetFullScreen_ReappliesWithCurrentResolution()
        {
            var width = _service.ResolutionWidth.CurrentValue;
            var height = _service.ResolutionHeight.CurrentValue;
            var next = !_service.IsFullScreen.CurrentValue;

            _service.SetFullScreen(next);

            Assert.That(_service.IsFullScreen.CurrentValue, Is.EqualTo(next));
            Assert.That(_applier.ResolutionCalls, Is.EqualTo(new[] { (width, height, next) }));
        }

        [Test]
        public void SetQualityLevel_UpdatesStateAndApplies()
        {
            // ヘッドレス環境では画質レベルが1つしか無いため、次のレベル（循環）を使う
            var count = _service.QualityLevelNames.Count;
            var target = (_service.QualityLevel.CurrentValue + 1) % count;

            _service.SetQualityLevel(target);

            Assert.That(_service.QualityLevel.CurrentValue, Is.EqualTo(target));
            Assert.That(_applier.QualityCalls, Is.EqualTo(new[] { target }));
        }

        [Test]
        public void SetQualityLevel_OutOfRange_Clamps()
        {
            _service.SetQualityLevel(int.MaxValue);
            Assert.That(
                _service.QualityLevel.CurrentValue,
                Is.EqualTo(_service.QualityLevelNames.Count - 1)
            );

            _service.SetQualityLevel(-5);
            Assert.That(_service.QualityLevel.CurrentValue, Is.EqualTo(0));
            Assert.That(
                _applier.QualityCalls,
                Is.EqualTo(new[] { _service.QualityLevelNames.Count - 1, 0 })
            );
        }

        [Test]
        public void SetVSyncEnabled_UpdatesStateAndApplies()
        {
            var next = !_service.VSyncEnabled.CurrentValue;

            _service.SetVSyncEnabled(next);

            Assert.That(_service.VSyncEnabled.CurrentValue, Is.EqualTo(next));
            Assert.That(_applier.VSyncCalls, Is.EqualTo(new[] { next }));
        }

        [Test]
        public void SetTargetFrameRate_UpdatesStateAndApplies()
        {
            _service.SetTargetFrameRate(60);

            Assert.That(_service.TargetFrameRate.CurrentValue, Is.EqualTo(60));
            Assert.That(_applier.FrameRateCalls, Is.EqualTo(new[] { 60 }));
        }

        [Test]
        public void SetTargetFrameRate_BelowMinusOne_NormalizesToUnlimited()
        {
            _service.SetTargetFrameRate(-30);

            Assert.That(_service.TargetFrameRate.CurrentValue, Is.EqualTo(-1));
            Assert.That(_applier.FrameRateCalls, Is.EqualTo(new[] { -1 }));
        }

        [Test]
        public void InitialResolution_UsesWindowSize_NotDisplayResolution()
        {
            var display = new FakeDisplaySource(
                windowWidth: 1280,
                windowHeight: 720,
                isFullScreen: false,
                availableResolutions: new List<Resolution>
                {
                    new Resolution { width = 1280, height = 720 },
                    new Resolution { width = 2560, height = 1440 },
                }
            );
            using var service = new GraphicsService(_applier, display);

            Assert.That(service.ResolutionWidth.CurrentValue, Is.EqualTo(1280));
            Assert.That(service.ResolutionHeight.CurrentValue, Is.EqualTo(720));
            Assert.That(service.IsFullScreen.CurrentValue, Is.False);
            Assert.That(service.AvailableResolutions.Count, Is.EqualTo(2));

            service.SetFullScreen(true);
            Assert.That(_applier.ResolutionCalls, Is.EqualTo(new[] { (1280, 720, true) }));
        }

        [Test]
        public void AvailableResolutions_CannotBeMutatedThroughReturnedList()
        {
            var resolutions = _service.AvailableResolutions;
            var count = resolutions.Count;

            Assert.That(resolutions, Is.Not.InstanceOf<List<Resolution>>());
            if (resolutions is System.Collections.IList list)
            {
                Assert.Throws<NotSupportedException>(() => list.Add(resolutions[0]));
                Assert.Throws<NotSupportedException>(() => list[0] = resolutions[0]);
            }

            Assert.That(_service.AvailableResolutions.Count, Is.EqualTo(count));
        }

        [Test]
        public void QualityLevelNames_CannotBeMutatedThroughReturnedList()
        {
            var names = _service.QualityLevelNames;
            var count = names.Count;

            Assert.That(names, Is.Not.InstanceOf<List<string>>());
            if (names is System.Collections.IList list)
            {
                Assert.Throws<NotSupportedException>(() => list.Add("Extra"));
                Assert.Throws<NotSupportedException>(() => list[0] = "Extra");
            }

            Assert.That(_service.QualityLevelNames.Count, Is.EqualTo(count));
        }

        private sealed class FakeApplier : IGraphicsApplier
        {
            public List<(int Width, int Height, bool IsFullScreen)> ResolutionCalls { get; } =
                new();
            public List<int> QualityCalls { get; } = new();
            public List<bool> VSyncCalls { get; } = new();
            public List<int> FrameRateCalls { get; } = new();

            public void ApplyResolution(int width, int height, bool isFullScreen) =>
                ResolutionCalls.Add((width, height, isFullScreen));

            public void ApplyQualityLevel(int qualityLevel) => QualityCalls.Add(qualityLevel);

            public void ApplyVSync(bool enabled) => VSyncCalls.Add(enabled);

            public void ApplyTargetFrameRate(int targetFrameRate) =>
                FrameRateCalls.Add(targetFrameRate);
        }

        private sealed class FakeDisplaySource : IGraphicsDisplaySource
        {
            public FakeDisplaySource(
                int windowWidth,
                int windowHeight,
                bool isFullScreen,
                List<Resolution> availableResolutions
            )
            {
                CurrentWidth = windowWidth;
                CurrentHeight = windowHeight;
                IsFullScreen = isFullScreen;
                AvailableResolutions = availableResolutions;
            }

            public int CurrentWidth { get; }
            public int CurrentHeight { get; }
            public bool IsFullScreen { get; }
            public IReadOnlyList<Resolution> AvailableResolutions { get; }
        }
    }
}
