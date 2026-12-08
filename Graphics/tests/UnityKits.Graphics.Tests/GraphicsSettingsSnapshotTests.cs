using System;
using NUnit.Framework;

namespace UnityKits.Graphics.Tests
{
    public sealed class GraphicsSettingsSnapshotTests
    {
        [Test]
        public void FluentWithMethods_ProduceUpdatedCopiesWithoutMutatingOriginal()
        {
            var original = new GraphicsSettingsSnapshot(
                new DisplayResolution(1280, 720),
                DisplayFullScreenMode.Windowed,
                qualityLevel: 0,
                vSyncCount: 0,
                targetFrameRate: 60
            );

            var updated = original
                .WithResolution(2560, 1440)
                .WithFullScreen(true, DisplayFullScreenMode.ExclusiveFullScreen)
                .WithQualityLevel(2)
                .WithVSyncEnabled(true)
                .WithTargetFrameRate(120);

            Assert.That(original.Resolution, Is.EqualTo(new DisplayResolution(1280, 720)));
            Assert.That(original.IsFullScreen, Is.False);
            Assert.That(original.VSyncEnabled, Is.False);

            Assert.That(updated.Resolution, Is.EqualTo(new DisplayResolution(2560, 1440)));
            Assert.That(updated.FullScreenMode, Is.EqualTo(DisplayFullScreenMode.ExclusiveFullScreen));
            Assert.That(updated.IsFullScreen, Is.True);
            Assert.That(updated.QualityLevel, Is.EqualTo(2));
            Assert.That(updated.VSyncCount, Is.EqualTo(1));
            Assert.That(updated.VSyncEnabled, Is.True);
            Assert.That(updated.TargetFrameRate, Is.EqualTo(120));
            Assert.That(updated != original, Is.True);
        }

        [Test]
        public void RemainingWithOverloads_UpdateExpectedFields()
        {
            var baseSnapshot = new GraphicsSettingsSnapshot(
                new DisplayResolution(1280, 720, DisplayRefreshRate.FromHz(60)),
                DisplayFullScreenMode.ExclusiveFullScreen,
                qualityLevel: 1,
                vSyncCount: 1,
                targetFrameRate: 60
            );

            var resWithRate = new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(144));
            var withRes = baseSnapshot.WithResolution(resWithRate);
            Assert.That(withRes.Resolution, Is.EqualTo(resWithRate));

            var withMode = baseSnapshot.WithFullScreenMode(DisplayFullScreenMode.MaximizedWindow);
            Assert.That(withMode.FullScreenMode, Is.EqualTo(DisplayFullScreenMode.MaximizedWindow));
            Assert.That(withMode.IsFullScreen, Is.True);

            var withWindowed = baseSnapshot.WithFullScreen(false);
            Assert.That(withWindowed.FullScreenMode, Is.EqualTo(DisplayFullScreenMode.Windowed));
            Assert.That(withWindowed.IsFullScreen, Is.False);

            var withDefaultFullScreen = withWindowed.WithFullScreen(true);
            Assert.That(withDefaultFullScreen.FullScreenMode, Is.EqualTo(DisplayFullScreenMode.FullScreenWindow));
            Assert.That(withDefaultFullScreen.IsFullScreen, Is.True);

            var withVSyncCount = baseSnapshot.WithVSyncCount(3);
            Assert.That(withVSyncCount.VSyncCount, Is.EqualTo(3));
            Assert.That(withVSyncCount.VSyncEnabled, Is.True);

            var withVSyncDisabled = withVSyncCount.WithVSyncEnabled(false);
            Assert.That(withVSyncDisabled.VSyncCount, Is.EqualTo(0));
            Assert.That(withVSyncDisabled.VSyncEnabled, Is.False);
        }

        [Test]
        public void WithFullScreenAndWithFullScreenMode_InvalidValues_ThrowArgumentOutOfRangeException()
        {
            var snapshot = new GraphicsSettingsSnapshot(
                new DisplayResolution(1280, 720),
                DisplayFullScreenMode.Windowed,
                qualityLevel: 0,
                vSyncCount: 0,
                targetFrameRate: 60
            );

            Assert.That(
                () => snapshot.WithFullScreen(true, DisplayFullScreenMode.Windowed),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                () => snapshot.WithFullScreen(true, (DisplayFullScreenMode)99),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                () => snapshot.WithFullScreenMode((DisplayFullScreenMode)99),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
        }

        [Test]
        public void ToString_ReturnsFormattedSummary()
        {
            var snapshot = new GraphicsSettingsSnapshot(
                new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(144)),
                DisplayFullScreenMode.FullScreenWindow,
                qualityLevel: 2,
                vSyncCount: 1,
                targetFrameRate: 144
            );

            Assert.That(
                snapshot.ToString(),
                Is.EqualTo("1920x1080 @ 144Hz, FullScreenWindow, Quality=2, VSync=1, TargetFPS=144")
            );
        }

        [Test]
        public void EqualityHashCodeAndSingleFieldDifferences_WorkAsExpected()
        {
            var baseline = new GraphicsSettingsSnapshot(
                new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(60)),
                DisplayFullScreenMode.FullScreenWindow,
                qualityLevel: 1,
                vSyncCount: 1,
                targetFrameRate: 60
            );
            var equivalent = new GraphicsSettingsSnapshot(
                new DisplayResolution(1920, 1080, new DisplayRefreshRate(120, 2)),
                DisplayFullScreenMode.FullScreenWindow,
                qualityLevel: 1,
                vSyncCount: 1,
                targetFrameRate: 60
            );

            Assert.That(baseline == equivalent, Is.True);
            Assert.That(baseline != equivalent, Is.False);
            Assert.That(baseline.Equals(equivalent), Is.True);
            Assert.That(baseline.Equals((object)equivalent), Is.True);
            Assert.That(baseline.GetHashCode(), Is.EqualTo(equivalent.GetHashCode()));

            Assert.That(baseline.Equals(null), Is.False);
            Assert.That(baseline.Equals("snapshot"), Is.False);

            var diffResolution = baseline.WithResolution(2560, 1440);
            var diffMode = baseline.WithFullScreenMode(DisplayFullScreenMode.Windowed);
            var diffQuality = baseline.WithQualityLevel(2);
            var diffVSync = baseline.WithVSyncCount(0);
            var diffFrameRate = baseline.WithTargetFrameRate(120);

            foreach (var variant in new[] { diffResolution, diffMode, diffQuality, diffVSync, diffFrameRate })
            {
                Assert.That(baseline == variant, Is.False);
                Assert.That(baseline != variant, Is.True);
                Assert.That(baseline.Equals(variant), Is.False);
                Assert.That(baseline.Equals((object)variant), Is.False);
            }
        }
    }
}
