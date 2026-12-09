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

        [Test]
        public void Comparison_SameAreaDifferentWidth_BreaksTieByWidth()
        {
            var portrait = new DisplayResolution(1080, 1920, DisplayRefreshRate.FromHz(60));
            var landscape = new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(60));

            Assert.That(portrait.PixelCount, Is.EqualTo(landscape.PixelCount));
            Assert.That(portrait.CompareTo(landscape), Is.LessThan(0));
            Assert.That(landscape.CompareTo(portrait), Is.GreaterThan(0));
            Assert.That(portrait < landscape, Is.True);
            Assert.That(portrait <= landscape, Is.True);
            Assert.That(portrait > landscape, Is.False);
            Assert.That(portrait >= landscape, Is.False);
            Assert.That(landscape > portrait, Is.True);
            Assert.That(landscape >= portrait, Is.True);
        }

        [Test]
        public void EqualityAndComparisonOperators_CoverAllCases()
        {
            var a = new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(60));
            var same = new DisplayResolution(1920, 1080, new DisplayRefreshRate(120, 2));
            var larger = new DisplayResolution(2560, 1440, DisplayRefreshRate.FromHz(60));

            Assert.That(a == same, Is.True);
            Assert.That(a != same, Is.False);
            Assert.That(a < same, Is.False);
            Assert.That(a <= same, Is.True);
            Assert.That(a > same, Is.False);
            Assert.That(a >= same, Is.True);
            Assert.That(a.CompareTo(same), Is.EqualTo(0));
            Assert.That(a.GetHashCode(), Is.EqualTo(same.GetHashCode()));

            Assert.That(a == larger, Is.False);
            Assert.That(a != larger, Is.True);
            Assert.That(a < larger, Is.True);
            Assert.That(a <= larger, Is.True);
            Assert.That(a > larger, Is.False);
            Assert.That(a >= larger, Is.False);
            Assert.That(larger > a, Is.True);
            Assert.That(larger >= a, Is.True);
            Assert.That(larger < a, Is.False);
            Assert.That(larger <= a, Is.False);
        }

        [Test]
        public void EqualsObject_HandlesMatchingDifferentNullAndOtherTypes()
        {
            var res = new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(60));
            object same = new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(60));
            object different = new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(144));
            object otherType = "1920x1080";

            Assert.That(res.Equals(same), Is.True);
            Assert.That(res.Equals(different), Is.False);
            Assert.That(res.Equals(null), Is.False);
            Assert.That(res.Equals(otherType), Is.False);
        }

        [Test]
        public void DefaultResolution_HasZeroAspectRatio()
        {
            var defaultResolution = default(DisplayResolution);

            Assert.That(defaultResolution.Width, Is.EqualTo(0));
            Assert.That(defaultResolution.Height, Is.EqualTo(0));
            Assert.That(defaultResolution.AspectRatio, Is.EqualTo(0d));
        }

        [Test]
        public void HasSameSize_ReturnsFalseWhenWidthOrHeightDiffers()
        {
            var baseRes = new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(60));
            var differentWidth = new DisplayResolution(1280, 1080, DisplayRefreshRate.FromHz(60));
            var differentHeight = new DisplayResolution(1920, 720, DisplayRefreshRate.FromHz(60));
            var bothDifferent = new DisplayResolution(1280, 720, DisplayRefreshRate.FromHz(60));

            Assert.That(baseRes.HasSameSize(differentWidth), Is.False);
            Assert.That(baseRes.HasSameSize(differentHeight), Is.False);
            Assert.That(baseRes.HasSameSize(bothDifferent), Is.False);
        }

        [Test]
        public void ToString_FormatsWithAndWithoutRefreshRate()
        {
            var withoutRate = new DisplayResolution(1280, 720);
            var withUnspecified = new DisplayResolution(1280, 720, DisplayRefreshRate.Unspecified);
            var withRate = new DisplayResolution(2560, 1440, new DisplayRefreshRate(60000, 1001));

            Assert.That(withoutRate.ToString(), Is.EqualTo("1280x720"));
            Assert.That(withUnspecified.ToString(), Is.EqualTo("1280x720"));
            Assert.That(withRate.ToString(), Is.EqualTo("2560x1440 @ 59.94Hz"));
        }
    }
}
