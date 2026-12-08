using System.Collections.Generic;
using NUnit.Framework;
using R3;

namespace UnityKits.Graphics.R3.Tests.EditMode
{
    public sealed class GraphicsR3EditModeTests
    {
        [Test]
        public void R3Adapter_ObservesDeterministicTransitionsAndStopsOnDispose()
        {
            var display = new FakeDisplaySource();
            var service = new GraphicsService(new FakeApplier(), display);
            var frameRates = new List<int>();
            var qualityNames = new List<string?>();
            var widths = new List<int>();

            var subs = new DisposableBag();
            service.ObserveTargetFrameRate().Subscribe(frameRates.Add).AddTo(ref subs);
            service.ObserveQualityLevelName().Subscribe(qualityNames.Add).AddTo(ref subs);
            service.ObserveResolutionWidth().Subscribe(widths.Add).AddTo(ref subs);

            service.SetTargetFrameRate(120);
            service.SetQualityLevel(2);
            service.SetResolution(1920, 1080);

            subs.Dispose();

            service.SetTargetFrameRate(30);
            service.SetQualityLevel(0);
            service.SetResolution(2560, 1440);

            Assert.That(frameRates, Is.EqualTo(new[] { 60, 120 }));
            Assert.That(qualityNames, Is.EqualTo(new string?[] { "Medium", "High" }));
            Assert.That(widths, Is.EqualTo(new[] { 1280, 1920 }));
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
            public DisplayResolution CurrentResolution =>
                new DisplayResolution(1280, 720, DisplayRefreshRate.FromHz(60));
            public DisplayFullScreenMode CurrentFullScreenMode => DisplayFullScreenMode.Windowed;
            public IReadOnlyList<DisplayResolution> AvailableResolutions => new[] { CurrentResolution };
            public IReadOnlyList<string> QualityLevelNames => new[] { "Low", "Medium", "High" };
            public int CurrentQualityLevel => 1;
            public int CurrentVSyncCount => 0;
            public int CurrentTargetFrameRate => 60;
        }
    }
}
