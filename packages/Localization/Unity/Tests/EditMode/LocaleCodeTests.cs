using System;
using NUnit.Framework;

namespace UnityKits.Localization.Tests.EditMode
{
    public sealed class LocaleCodeTests
    {
        [Test]
        public void Parse_NormalizesBcp47CasingAndSeparators()
        {
            Assert.That(LocaleCode.Parse("EN_us").Value, Is.EqualTo("en-US"));
            Assert.That(LocaleCode.Parse("zh_hans_cn").Value, Is.EqualTo("zh-Hans-CN"));
            Assert.That(LocaleCode.Parse("  JA ").Value, Is.EqualTo("ja"));
        }

        [Test]
        public void TryGetParent_ResolvesHierarchyUntilRoot()
        {
            var leaf = LocaleCode.Parse("zh-Hans-CN");
            Assert.That(leaf.TryGetParent(out var script), Is.True);
            Assert.That(script.Value, Is.EqualTo("zh-Hans"));
            Assert.That(script.TryGetParent(out var lang), Is.True);
            Assert.That(lang.Value, Is.EqualTo("zh"));
            Assert.That(lang.TryGetParent(out _), Is.False);
        }

        [Test]
        public void Equality_IsCaseInsensitive()
        {
            var a = LocaleCode.Parse("en-US");
            var b = LocaleCode.Parse("EN_us");
            Assert.That(a, Is.EqualTo(b));
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
        }

        [Test]
        public void Parse_InvalidInput_ThrowsFormatException()
        {
            Assert.Throws<FormatException>(() => LocaleCode.Parse(""));
            Assert.Throws<FormatException>(() => LocaleCode.Parse("en--US"));
            Assert.Throws<FormatException>(() => LocaleCode.Parse("en/US"));
        }
    }
}
