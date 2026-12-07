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
    }
}
