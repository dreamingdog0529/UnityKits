using System;
using NUnit.Framework;

namespace UnityKits.Graphics.Tests
{
    public sealed class DisplayResolutionTests
    {
        [Test]
        public void Constructor_ValidatesPositiveDimensions()
        {
            Assert.That(() => new DisplayResolution(0, 1080), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => new DisplayResolution(1920, 0), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => new DisplayResolution(-1, 1080), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => new DisplayResolution(1920, -10), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void PropertiesAndWithRefreshRate_WorkAsExpected()
        {
            var hd = new DisplayResolution(1920, 1080);
            var hd144 = hd.WithRefreshRate(DisplayRefreshRate.FromHz(144));

            Assert.That(hd.Width, Is.EqualTo(1920));
            Assert.That(hd.Height, Is.EqualTo(1080));
            Assert.That(hd.PixelCount, Is.EqualTo(2_073_600L));
            Assert.That(hd.AspectRatio, Is.EqualTo(1920d / 1080d).Within(1e-9));
            Assert.That(hd.RefreshRate.IsSpecified, Is.False);
            Assert.That(hd.ToString(), Is.EqualTo("1920x1080"));

            Assert.That(hd144.HasSameSize(hd), Is.True);
            Assert.That(hd144, Is.Not.EqualTo(hd));
            Assert.That(hd144.ToString(), Is.EqualTo("1920x1080 @ 144Hz"));
        }

        [Test]
        public void Comparison_OrdersByPixelCountThenWidthThenRefreshRate()
        {
            var r720 = new DisplayResolution(1280, 720, DisplayRefreshRate.FromHz(60));
            var r1080_60 = new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(60));
            var r1080_144 = new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(144));

            Assert.That(r720 < r1080_60, Is.True);
            Assert.That(r1080_60 < r1080_144, Is.True);
            Assert.That(r1080_144 > r720, Is.True);
        }
    }
}
