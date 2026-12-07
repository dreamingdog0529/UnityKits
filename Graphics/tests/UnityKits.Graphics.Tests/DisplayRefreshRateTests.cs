using System;
using NUnit.Framework;

namespace UnityKits.Graphics.Tests
{
    public sealed class DisplayRefreshRateTests
    {
        [Test]
        public void Unspecified_HasZeroValueAndIsNotSpecified()
        {
            var rate = DisplayRefreshRate.Unspecified;

            Assert.That(rate.IsSpecified, Is.False);
            Assert.That(rate.Numerator, Is.EqualTo(0u));
            Assert.That(rate.Denominator, Is.EqualTo(0u));
            Assert.That(rate.Value, Is.EqualTo(0d));
            Assert.That(rate.ToString(), Is.EqualTo("Unspecified"));
        }

        [Test]
        public void FromHz_CreatesExpectedRatio()
        {
            var rate = DisplayRefreshRate.FromHz(144);

            Assert.That(rate.IsSpecified, Is.True);
            Assert.That(rate.Numerator, Is.EqualTo(144u));
            Assert.That(rate.Denominator, Is.EqualTo(1u));
            Assert.That(rate.Value, Is.EqualTo(144d));
            Assert.That(rate.ToString(), Is.EqualTo("144Hz"));
            Assert.That(DisplayRefreshRate.FromHz(0), Is.EqualTo(DisplayRefreshRate.Unspecified));
        }

        [Test]
        public void ZeroDenominatorWithPositiveNumerator_Throws()
        {
            Assert.That(() => new DisplayRefreshRate(60, 0), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void EquivalentFractions_AreEqualWithSameHashCode()
        {
            var a = new DisplayRefreshRate(60000, 1000);
            var b = DisplayRefreshRate.FromHz(60);

            Assert.That(a, Is.EqualTo(b));
            Assert.That(a == b, Is.True);
            Assert.That(a != b, Is.False);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
        }

        [Test]
        public void ComparisonOperators_OrderByRate()
        {
            var unspecified = DisplayRefreshRate.Unspecified;
            var hz5994 = new DisplayRefreshRate(60000, 1001);
            var hz60 = DisplayRefreshRate.FromHz(60);
            var hz120 = DisplayRefreshRate.FromHz(120);

            Assert.That(unspecified < hz5994, Is.True);
            Assert.That(hz5994 < hz60, Is.True);
            Assert.That(hz60 <= DisplayRefreshRate.FromHz(60), Is.True);
            Assert.That(hz120 > hz60, Is.True);
            Assert.That(hz120 >= DisplayRefreshRate.FromHz(120), Is.True);
            Assert.That(hz5994.ToString(), Is.EqualTo("59.94Hz"));
        }
    }
}
