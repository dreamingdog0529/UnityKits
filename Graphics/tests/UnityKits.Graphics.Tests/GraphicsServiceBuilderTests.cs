using System;
using System.Collections.Generic;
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
                () => new GraphicsServiceBuilder(null!, display),
                Throws
                    .TypeOf<ArgumentNullException>()
                    .With.Property(nameof(ArgumentNullException.ParamName))
                    .EqualTo("applier")
            );
            Assert.That(
                () => new GraphicsServiceBuilder(applier, null!),
                Throws
                    .TypeOf<ArgumentNullException>()
                    .With.Property(nameof(ArgumentNullException.ParamName))
                    .EqualTo("displaySource")
            );
            Assert.That(
                () => GraphicsService.Create(null!, display),
                Throws
                    .TypeOf<ArgumentNullException>()
                    .With.Property(nameof(ArgumentNullException.ParamName))
                    .EqualTo("applier")
            );
            Assert.That(
                () => GraphicsService.Create(applier, null!),
                Throws
                    .TypeOf<ArgumentNullException>()
                    .With.Property(nameof(ArgumentNullException.ParamName))
                    .EqualTo("displaySource")
            );

            Assert.That(
                () => builder.WithPreferredFullScreenMode(DisplayFullScreenMode.Windowed),
                Throws
                    .TypeOf<ArgumentOutOfRangeException>()
                    .With.Property(nameof(ArgumentOutOfRangeException.ParamName))
                    .EqualTo("mode")
            );
            Assert.That(
                () => builder.WithPreferredFullScreenMode((DisplayFullScreenMode)99),
                Throws
                    .TypeOf<ArgumentOutOfRangeException>()
                    .With.Property(nameof(ArgumentOutOfRangeException.ParamName))
                    .EqualTo("mode")
            );

            Assert.That(() => builder.WithInitialSnapshot(default), Throws.TypeOf<ArgumentOutOfRangeException>());

            var invalidModeSnapshot = new GraphicsSettingsSnapshot(
                new DisplayResolution(1920, 1080),
                (DisplayFullScreenMode)99,
                qualityLevel: 0,
                vSyncCount: 0,
                targetFrameRate: 60
            );
            Assert.That(
                () => builder.WithInitialSnapshot(invalidModeSnapshot),
                Throws
                    .TypeOf<ArgumentOutOfRangeException>()
                    .With.Property(nameof(ArgumentOutOfRangeException.ParamName))
                    .EqualTo("snapshot")
            );

            Assert.That(
                () => builder.Configure(null!),
                Throws
                    .TypeOf<ArgumentNullException>()
                    .With.Property(nameof(ArgumentNullException.ParamName))
                    .EqualTo("configure")
            );
        }

        [Test]
        public void Builder_WithInitialSnapshot_PropagatesApplyExpensiveChangesFalse()
        {
            var applier = new GraphicsServiceTests.FakeApplier();
            var display = new GraphicsServiceTests.FakeDisplaySource
            {
                CurrentResolution = new DisplayResolution(1280, 720),
                CurrentFullScreenMode = DisplayFullScreenMode.Windowed,
                QualityLevelNames = new[] { "Low", "Medium", "High" },
                CurrentQualityLevel = 0,
            };

            var initial = new GraphicsSettingsSnapshot(
                new DisplayResolution(1280, 720),
                DisplayFullScreenMode.Windowed,
                qualityLevel: 2,
                vSyncCount: 0,
                targetFrameRate: -1
            );

            var service = GraphicsService
                .Create(applier, display)
                .WithInitialSnapshot(initial, applyExpensiveChanges: false)
                .Build();

            Assert.That(service.QualityLevel, Is.EqualTo(2));
            Assert.That(applier.QualityCalls, Is.EqualTo(new[] { (2, false) }));
        }

        [Test]
        public void Builder_MultipleConfigureDelegates_RunInRegistrationOrder()
        {
            var applier = new GraphicsServiceTests.FakeApplier();
            var display = new GraphicsServiceTests.FakeDisplaySource
            {
                CurrentResolution = new DisplayResolution(1280, 720),
                CurrentFullScreenMode = DisplayFullScreenMode.Windowed,
                QualityLevelNames = new[] { "Low", "Medium", "High" },
                CurrentQualityLevel = 0,
            };
            var executionOrder = new List<string>();

            var service = GraphicsService
                .Create(applier, display)
                .Configure(g =>
                {
                    executionOrder.Add("first");
                    g.SetTargetFrameRate(60);
                    g.SetQualityLevel(1);
                })
                .Configure(g =>
                {
                    executionOrder.Add("second");
                    g.SetTargetFrameRate(120);
                })
                .Configure(g =>
                {
                    executionOrder.Add("third");
                    g.SetTargetFrameRate(144);
                })
                .Build();

            Assert.That(executionOrder, Is.EqualTo(new List<string> { "first", "second", "third" }));
            Assert.That(service.QualityLevel, Is.EqualTo(1));
            Assert.That(service.TargetFrameRate, Is.EqualTo(144));
            Assert.That(applier.FrameRateCalls, Is.EqualTo(new List<int> { 144 }));
            Assert.That(applier.QualityCalls, Is.EqualTo(new[] { (1, true) }));
        }

        [Test]
        public void Builder_EmptyBuild_DoesNotCallApplier()
        {
            var applier = new GraphicsServiceTests.FakeApplier();
            var display = new GraphicsServiceTests.FakeDisplaySource();

            var service = GraphicsService.Create(applier, display).Build();

            Assert.That(service.Resolution, Is.EqualTo(display.CurrentResolution));
            Assert.That(applier.ResolutionCalls, Is.Empty);
            Assert.That(applier.QualityCalls, Is.Empty);
            Assert.That(applier.VSyncCalls, Is.Empty);
            Assert.That(applier.FrameRateCalls, Is.Empty);
        }

        [Test]
        public void Builder_WhenConfigureThrows_DiscardsBatchAndDoesNotCallApplier()
        {
            var applier = new GraphicsServiceTests.FakeApplier();
            var display = new GraphicsServiceTests.FakeDisplaySource
            {
                CurrentResolution = new DisplayResolution(1280, 720),
                CurrentFullScreenMode = DisplayFullScreenMode.Windowed,
                QualityLevelNames = new[] { "Low", "Medium", "High" },
                CurrentQualityLevel = 0,
                CurrentVSyncCount = 0,
                CurrentTargetFrameRate = 60,
            };

            var initial = new GraphicsSettingsSnapshot(
                new DisplayResolution(1920, 1080),
                DisplayFullScreenMode.FullScreenWindow,
                qualityLevel: 2,
                vSyncCount: 1,
                targetFrameRate: 144
            );

            IGraphicsService? capturedService = null;

            var builder = GraphicsService
                .Create(applier, display)
                .WithInitialSnapshot(initial)
                .Configure(g =>
                {
                    capturedService = g;
                    g.SetVSyncCount(2);
                })
                .Configure(_ => throw new InvalidOperationException("Configure failed."));

            Assert.That(() => builder.Build(), Throws.TypeOf<InvalidOperationException>());

            Assert.That(applier.ResolutionCalls, Is.Empty);
            Assert.That(applier.QualityCalls, Is.Empty);
            Assert.That(applier.VSyncCalls, Is.Empty);
            Assert.That(applier.FrameRateCalls, Is.Empty);

            Assert.That(capturedService, Is.Not.Null);
            Assert.That(capturedService!.Resolution, Is.EqualTo(new DisplayResolution(1280, 720)));
            Assert.That(capturedService.FullScreenMode, Is.EqualTo(DisplayFullScreenMode.Windowed));
            Assert.That(capturedService.QualityLevel, Is.EqualTo(0));
            Assert.That(capturedService.VSyncCount, Is.EqualTo(0));
            Assert.That(capturedService.TargetFrameRate, Is.EqualTo(60));
        }
    }
}
