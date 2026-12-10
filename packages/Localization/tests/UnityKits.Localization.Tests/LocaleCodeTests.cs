using System;
using System.Globalization;
using NUnit.Framework;

namespace UnityKits.Localization.Tests
{
    [TestFixture]
    public sealed class LocaleCodeTests
    {
        [Test]
        public void Parse_NormalizesBcp47CasingAndSeparators()
        {
            Assert.That(LocaleCode.Parse("EN_us").Value, Is.EqualTo("en-US"));
            Assert.That(LocaleCode.Parse("zh_hans_cn").Value, Is.EqualTo("zh-Hans-CN"));
            Assert.That(LocaleCode.Parse("  JA ").Value, Is.EqualTo("ja"));
            Assert.That(LocaleCode.Parse("es_419").Value, Is.EqualTo("es-419"));
            Assert.That(LocaleCode.Parse("sl-ROZAJ-BISKE").Value, Is.EqualTo("sl-rozaj-biske"));
        }

        [Test]
        public void Empty_HasExpectedProperties()
        {
            var empty = LocaleCode.Empty;

            Assert.That(empty.IsEmpty, Is.True);
            Assert.That(empty.Value, Is.EqualTo(string.Empty));
            Assert.That(empty.ToString(), Is.EqualTo(string.Empty));
            Assert.That(empty.TryGetParent(out var parent), Is.False);
            Assert.That(parent.IsEmpty, Is.True);
            Assert.That(empty.ToCultureInfo(), Is.EqualTo(CultureInfo.InvariantCulture));
        }

        [Test]
        public void TryGetParent_ResolvesHierarchyUntilRoot()
        {
            var leaf = LocaleCode.Parse("zh-Hans-CN");
            Assert.That(leaf.TryGetParent(out var script), Is.True);
            Assert.That(script.Value, Is.EqualTo("zh-Hans"));
            Assert.That(script.TryGetParent(out var lang), Is.True);
            Assert.That(lang.Value, Is.EqualTo("zh"));
            Assert.That(lang.TryGetParent(out var none), Is.False);
            Assert.That(none.IsEmpty, Is.True);
        }

        [Test]
        public void Equality_IsCaseInsensitive()
        {
            var a = LocaleCode.Parse("en-US");
            var b = LocaleCode.Parse("EN_us");
            var c = LocaleCode.Parse("ja");

            Assert.That(a, Is.EqualTo(b));
            Assert.That(a.Equals((object)b), Is.True);
            Assert.That(a.Equals("en-US"), Is.False);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
            Assert.That(a == b, Is.True);
            Assert.That(a != b, Is.False);
            Assert.That(a == c, Is.False);
            Assert.That(a != c, Is.True);
        }

        [Test]
        public void ComparisonOperators_OrderCaseInsensitively()
        {
            var en = LocaleCode.Parse("en");
            var enUs = LocaleCode.Parse("en-US");
            var enUsSame = LocaleCode.Parse("EN_us");
            var ja = LocaleCode.Parse("ja");

            Assert.That(en < enUs, Is.True);
            Assert.That(en <= enUs, Is.True);
            Assert.That(enUs > en, Is.True);
            Assert.That(enUs >= en, Is.True);
            Assert.That(enUs < ja, Is.True);
            Assert.That(ja > enUs, Is.True);

            Assert.That(enUs < enUsSame, Is.False);
            Assert.That(enUs > enUsSame, Is.False);
            Assert.That(enUs <= enUsSame, Is.True);
            Assert.That(enUs >= enUsSame, Is.True);
            Assert.That(enUs.CompareTo(enUsSame), Is.EqualTo(0));
            Assert.That(en.CompareTo(ja), Is.LessThan(0));
            Assert.That(ja.CompareTo(en), Is.GreaterThan(0));
        }

        [Test]
        public void ToCultureInfo_ResolvesValidLocale()
        {
            var enUs = LocaleCode.Parse("en-US");
            var culture = enUs.ToCultureInfo();

            Assert.That(culture.Name, Is.EqualTo("en-US"));
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("a")]
        [TestCase("12")]
        [TestCase("en--US")]
        [TestCase("-en")]
        [TestCase("en-")]
        [TestCase("en/US")]
        [TestCase("en US")]
        [TestCase("日本語")]
        public void Parse_InvalidInput_ThrowsFormatException(string input)
        {
            Assert.Throws<FormatException>(() => LocaleCode.Parse(input));
            Assert.That(LocaleCode.TryParse(input, out var parsed), Is.False);
            Assert.That(parsed.IsEmpty, Is.True);
        }

        [Test]
        public void TryParse_NullInput_ReturnsFalse()
        {
            Assert.That(LocaleCode.TryParse(null, out var parsed), Is.False);
            Assert.That(parsed.IsEmpty, Is.True);
        }
    }
}
