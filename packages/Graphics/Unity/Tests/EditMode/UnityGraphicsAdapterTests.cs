using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Graphics;

namespace UnityKits.Graphics.Unity.Tests.EditMode
{
    public sealed class UnityGraphicsAdapterTests
    {
        private int _originalVSyncCount;
        private int _originalTargetFrameRate;

        [SetUp]
        public void SetUp()
        {
            _originalVSyncCount = QualitySettings.vSyncCount;
            _originalTargetFrameRate = Application.targetFrameRate;
        }

        [TearDown]
        public void TearDown()
        {
            QualitySettings.vSyncCount = _originalVSyncCount;
            Application.targetFrameRate = _originalTargetFrameRate;
        }

        [Test]
        public void UnityGraphicsDisplaySource_ReadsValidCurrentRuntimeState()
        {
            var source = new UnityGraphicsDisplaySource();

            Assert.That(source.CurrentResolution.Width, Is.GreaterThan(0));
            Assert.That(source.CurrentResolution.Height, Is.GreaterThan(0));
            Assert.That(source.CurrentFullScreenMode, Is.EqualTo(Screen.fullScreenMode.ToDisplayFullScreenMode()));
            Assert.That(source.AvailableResolutions, Is.Not.Empty);
            Assert.That(source.QualityLevelNames, Is.EqualTo(QualitySettings.names));
            Assert.That(source.CurrentQualityLevel, Is.EqualTo(QualitySettings.GetQualityLevel()));
            Assert.That(source.CurrentVSyncCount, Is.EqualTo(QualitySettings.vSyncCount));
            Assert.That(source.CurrentTargetFrameRate, Is.EqualTo(Application.targetFrameRate));
        }

        [Test]
        public void UnityGraphicsCreateService_ProducesDeduplicatedSortedResolutions()
        {
            var service = UnityGraphics.CreateService();

            Assert.That(service.AvailableResolutions, Is.Not.Empty);
            var seen = new HashSet<(int, int)>();
            long previousArea = -1;
            foreach (var r in service.AvailableResolutions)
            {
                Assert.That(seen.Add((r.Width, r.Height)), Is.True);
                Assert.That(r.PixelCount, Is.GreaterThanOrEqualTo(previousArea));
                previousArea = r.PixelCount;
            }
        }

        [Test]
        public void UnityGraphicsFactoryMethods_ConstructValidServices()
        {
            var direct = new GraphicsService();
            var viaCreate = GraphicsService.Create().Build();
            var viaUnityBuilder = UnityGraphics.CreateBuilder().Build();

            Assert.That(direct.Resolution.Width, Is.GreaterThan(0));
            Assert.That(viaCreate.Resolution.Width, Is.GreaterThan(0));
            Assert.That(viaUnityBuilder.Resolution.Width, Is.GreaterThan(0));
        }

        [Test]
        public void ConversionHelpers_RoundTripModesRefreshRatesAndResolutions()
        {
            foreach (
                var mode in new[]
                {
                    DisplayFullScreenMode.ExclusiveFullScreen,
                    DisplayFullScreenMode.FullScreenWindow,
                    DisplayFullScreenMode.MaximizedWindow,
                    DisplayFullScreenMode.Windowed,
                }
            )
            {
                Assert.That(mode.ToUnity().ToDisplayFullScreenMode(), Is.EqualTo(mode));
            }

            Assert.That(() => ((DisplayFullScreenMode)999).ToUnity(), Throws.TypeOf<ArgumentOutOfRangeException>());

            var rate = new DisplayRefreshRate(60000, 1001);
            Assert.That(rate.ToUnity().ToDisplayRefreshRate(), Is.EqualTo(rate));
            Assert.That(
                new RefreshRate { numerator = 60, denominator = 0 }.ToDisplayRefreshRate(),
                Is.EqualTo(DisplayRefreshRate.Unspecified)
            );
            Assert.That(
                new RefreshRate { numerator = 0, denominator = 60 }.ToDisplayRefreshRate(),
                Is.EqualTo(DisplayRefreshRate.Unspecified)
            );
            Assert.That(DisplayRefreshRate.Unspecified.ToUnity().denominator, Is.EqualTo(0u));

            var resolution = new DisplayResolution(1920, 1080, rate);
            var unityResolution = resolution.ToUnity();
            Assert.That(unityResolution.width, Is.EqualTo(1920));
            Assert.That(unityResolution.height, Is.EqualTo(1080));
            Assert.That(unityResolution.ToDisplayResolution(), Is.EqualTo(resolution));
            Assert.That(() => default(DisplayResolution).ToUnity(), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void UnityGraphicsApplier_AppliesValidSettingsAndRejectsInvalidArguments()
        {
            var applier = new UnityGraphicsApplier();

            applier.ApplyVSyncCount(1);
            Assert.That(QualitySettings.vSyncCount, Is.EqualTo(1));

            applier.ApplyTargetFrameRate(120);
            Assert.That(Application.targetFrameRate, Is.EqualTo(120));

            Assert.That(
                () => applier.ApplyResolution(default, DisplayFullScreenMode.Windowed),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                () => applier.ApplyResolution(new DisplayResolution(1280, 720), (DisplayFullScreenMode)99),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(() => applier.ApplyQualityLevel(-1), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => applier.ApplyVSyncCount(-1), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(
                () => applier.ApplyVSyncCount(GraphicsService.MaxVSyncCount + 1),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(() => applier.ApplyTargetFrameRate(-2), Throws.TypeOf<ArgumentOutOfRangeException>());
        }
    }
}
