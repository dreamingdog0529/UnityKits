using System;
using NUnit.Framework;

namespace UnityKits.Graphics.Tests
{
    public sealed class GraphicsServiceBuilderTests
    {
        [Test]
        public void Builder_AppliesPreferredModeInitialSnapshotAndConfigureInSingleBatch()
        {
            var applier = new GraphicsServiceTests.FakeApplier();
            var display = new GraphicsServiceTests.FakeDisplaySource
            {
                CurrentResolution = new DisplayResolution(1280, 720),
                CurrentFullScreenMode = DisplayFullScreenMode.Windowed,
                QualityLevelNames = new[] { "Low", "Medium", "High" },
            };

            var initial = new GraphicsSettingsSnapshot(
                new DisplayResolution(1920, 1080),
                DisplayFullScreenMode.Windowed,
                qualityLevel: 2,
                vSyncCount: 1,
                targetFrameRate: 120
            );

            var service = GraphicsService
                .Create(applier, display)
                .WithPreferredFullScreenMode(DisplayFullScreenMode.ExclusiveFullScreen)
                .WithInitialSnapshot(initial)
                .Configure(g => g.SetFullScreen(true))
                .Build();

            Assert.That(service.Resolution, Is.EqualTo(new DisplayResolution(1920, 1080)));
            Assert.That(service.FullScreenMode, Is.EqualTo(DisplayFullScreenMode.ExclusiveFullScreen));
            Assert.That(service.QualityLevel, Is.EqualTo(2));
            Assert.That(service.VSyncCount, Is.EqualTo(1));
            Assert.That(service.TargetFrameRate, Is.EqualTo(120));
            Assert.That(applier.ResolutionCalls.Count, Is.EqualTo(1));
        }

        [Test]
        public void Builder_InvalidArguments_Throw()
        {
            var applier = new GraphicsServiceTests.FakeApplier();
            var display = new GraphicsServiceTests.FakeDisplaySource();
            var builder = GraphicsService.Create(applier, display);

            Assert.That(
                () => builder.WithPreferredFullScreenMode(DisplayFullScreenMode.Windowed),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(() => builder.WithInitialSnapshot(default), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => builder.Configure(null!), Throws.TypeOf<ArgumentNullException>());
        }
    }
}
