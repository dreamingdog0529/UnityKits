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

        [Test]
        public void ZeroNumeratorWithPositiveDenominator_MatchesUnspecifiedExactly()
        {
            var rate = new DisplayRefreshRate(0, 60);
            var unspecified = DisplayRefreshRate.Unspecified;

            Assert.That(rate.IsSpecified, Is.False);
            Assert.That(rate.Numerator, Is.EqualTo(0u));
            Assert.That(rate.Denominator, Is.EqualTo(0u));
            Assert.That(rate.Value, Is.EqualTo(0d));
            Assert.That(rate.Equals(unspecified), Is.True);
            Assert.That(rate == unspecified, Is.True);
            Assert.That(rate != unspecified, Is.False);
            Assert.That(rate.CompareTo(unspecified), Is.EqualTo(0));
            Assert.That(rate.GetHashCode(), Is.EqualTo(unspecified.GetHashCode()));
            Assert.That(rate.ToString(), Is.EqualTo("Unspecified"));
        }

        [Test]
        public void Unspecified_EqualityComparisonAndHashCode_AreConsistent()
        {
            var a = DisplayRefreshRate.Unspecified;
            var b = default(DisplayRefreshRate);
            var specified = DisplayRefreshRate.FromHz(60);

            Assert.That(a.Equals(b), Is.True);
            Assert.That(a == b, Is.True);
            Assert.That(a != b, Is.False);
            Assert.That(a.CompareTo(b), Is.EqualTo(0));
            Assert.That(a < b, Is.False);
            Assert.That(a <= b, Is.True);
            Assert.That(a > b, Is.False);
            Assert.That(a >= b, Is.True);
            Assert.That(a.GetHashCode(), Is.EqualTo(0));
            Assert.That(b.GetHashCode(), Is.EqualTo(0));

            Assert.That(a.Equals(specified), Is.False);
            Assert.That(specified.Equals(a), Is.False);
            Assert.That(a.CompareTo(specified), Is.LessThan(0));
            Assert.That(specified.CompareTo(a), Is.GreaterThan(0));
        }

        [Test]
        public void EqualsObject_HandlesMatchingDifferentNullAndOtherTypes()
        {
            var rate = DisplayRefreshRate.FromHz(60);
            object same = new DisplayRefreshRate(120, 2);
            object different = DisplayRefreshRate.FromHz(144);
            object otherType = "60Hz";

            Assert.That(rate.Equals(same), Is.True);
            Assert.That(rate.Equals(different), Is.False);
            Assert.That(rate.Equals(null), Is.False);
            Assert.That(rate.Equals(otherType), Is.False);
        }

        [Test]
        public void UnitDenominatorFastPath_MatchesReducedFraction()
        {
            var unit = DisplayRefreshRate.FromHz(60);
            var reducible = new DisplayRefreshRate(120, 2);

            Assert.That(unit.Denominator, Is.EqualTo(1u));
            Assert.That(reducible.Denominator, Is.EqualTo(2u));
            Assert.That(unit.Equals(reducible), Is.True);
            Assert.That(reducible.Equals(unit), Is.True);
            Assert.That(unit == reducible, Is.True);
            Assert.That(unit != reducible, Is.False);
            Assert.That(unit.CompareTo(reducible), Is.EqualTo(0));
            Assert.That(unit.GetHashCode(), Is.EqualTo(reducible.GetHashCode()));
        }

        [Test]
        public void NearUIntMaxValue_ComparisonsAndEquality_DoNotOverflow()
        {
            var maxOverMax = new DisplayRefreshRate(uint.MaxValue, uint.MaxValue);
            var oneHz = DisplayRefreshRate.FromHz(1);
            var smaller = new DisplayRefreshRate(uint.MaxValue, uint.MaxValue - 1);
            var larger = new DisplayRefreshRate(uint.MaxValue - 1, uint.MaxValue - 2);
            var maxHz = new DisplayRefreshRate(uint.MaxValue, 1);
            var nearMaxHz = new DisplayRefreshRate(uint.MaxValue - 1, 1);

            Assert.That(maxOverMax.Equals(oneHz), Is.True);
            Assert.That(maxOverMax.CompareTo(oneHz), Is.EqualTo(0));
            Assert.That(maxOverMax.GetHashCode(), Is.EqualTo(oneHz.GetHashCode()));

            Assert.That(smaller < larger, Is.True);
            Assert.That(larger > smaller, Is.True);
            Assert.That(smaller == larger, Is.False);
            Assert.That(smaller != larger, Is.True);

            Assert.That(nearMaxHz < maxHz, Is.True);
            Assert.That(maxHz > nearMaxHz, Is.True);
            Assert.That(maxHz.Equals(maxHz), Is.True);
            Assert.That(maxHz.GetHashCode(), Is.EqualTo(new DisplayRefreshRate(uint.MaxValue, 1).GetHashCode()));
        }
    }
}
