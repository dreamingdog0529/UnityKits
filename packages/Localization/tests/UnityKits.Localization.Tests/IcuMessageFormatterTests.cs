using System;
using NUnit.Framework;

namespace UnityKits.Localization.Tests
{
    [TestFixture]
    public sealed class IcuMessageFormatterTests
    {
        [Test]
        public void NeedsFormatting_DetectsBracesAndApostrophes()
        {
            Assert.That(IcuMessageFormatter.NeedsFormatting(null), Is.False);
            Assert.That(IcuMessageFormatter.NeedsFormatting(string.Empty), Is.False);
            Assert.That(IcuMessageFormatter.NeedsFormatting("Plain text"), Is.False);
            Assert.That(IcuMessageFormatter.NeedsFormatting("Hello {name}"), Is.True);
            Assert.That(IcuMessageFormatter.NeedsFormatting("Dangling }"), Is.True);
            Assert.That(IcuMessageFormatter.NeedsFormatting("It''s escaped"), Is.True);
        }

        [Test]
        public void Format_EmptyOrPlainPattern_ReturnsExpectedText()
        {
            var formatter = new IcuMessageFormatter();
            var en = LocaleCode.Parse("en");

            Assert.That(formatter.Format(en, string.Empty, TextArgs.Empty), Is.EqualTo(string.Empty));
            Assert.That(formatter.Format(en, "Plain text", TextArgs.Empty), Is.EqualTo("Plain text"));
            Assert.That(
                formatter.Format(en, "Hello {name}", TextArgs.From(("name", "Alice"))),
                Is.EqualTo("Hello Alice")
            );
        }

        [Test]
        public void Format_PluralEnglishAndJapanese_ResolvesCorrectForms()
        {
            var formatter = new IcuMessageFormatter();
            var enPattern = "{count, plural, =0 {No items} one {# item} other {# items}}";
            var en = LocaleCode.Parse("en-US");

            Assert.That(formatter.Format(en, enPattern, TextArgs.From(("count", 0))), Is.EqualTo("No items"));
            Assert.That(formatter.Format(en, enPattern, TextArgs.From(("count", 1))), Is.EqualTo("1 item"));
            Assert.That(formatter.Format(en, enPattern, TextArgs.From(("count", 5))), Is.EqualTo("5 items"));

            var jaPattern = "{count, plural, =0 {アイテムなし} other {# 個のアイテム}}";
            var ja = LocaleCode.Parse("ja");
            Assert.That(formatter.Format(ja, jaPattern, TextArgs.From(("count", 0))), Is.EqualTo("アイテムなし"));
            Assert.That(formatter.Format(ja, jaPattern, TextArgs.From(("count", 3))), Is.EqualTo("3 個のアイテム"));
        }

        [Test]
        public void Format_SelectAndNestedPlural_ResolvesCorrectly()
        {
            var formatter = new IcuMessageFormatter();
            var pattern =
                "{gender, select, female {{count, plural, one {She has # apple} other {She has # apples}}} other {{count, plural, one {They have # apple} other {They have # apples}}}}";
            var en = LocaleCode.Parse("en");

            Assert.That(
                formatter.Format(en, pattern, TextArgs.From(("gender", "female"), ("count", 1))),
                Is.EqualTo("She has 1 apple")
            );
            Assert.That(
                formatter.Format(en, pattern, TextArgs.From(("gender", "female"), ("count", 3))),
                Is.EqualTo("She has 3 apples")
            );
            Assert.That(
                formatter.Format(en, pattern, TextArgs.From(("gender", "other"), ("count", 4))),
                Is.EqualTo("They have 4 apples")
            );
        }

        [Test]
        public void Format_SelectOrdinal_ResolvesEnglishOrdinals()
        {
            var formatter = new IcuMessageFormatter();
            var pattern = "{rank, selectordinal, one {#st} two {#nd} few {#rd} other {#th}}";
            var en = LocaleCode.Parse("en");

            Assert.That(formatter.Format(en, pattern, TextArgs.From(("rank", 1))), Is.EqualTo("1st"));
            Assert.That(formatter.Format(en, pattern, TextArgs.From(("rank", 2))), Is.EqualTo("2nd"));
            Assert.That(formatter.Format(en, pattern, TextArgs.From(("rank", 3))), Is.EqualTo("3rd"));
            Assert.That(formatter.Format(en, pattern, TextArgs.From(("rank", 4))), Is.EqualTo("4th"));
            Assert.That(formatter.Format(en, pattern, TextArgs.From(("rank", 21))), Is.EqualTo("21st"));
        }

        [Test]
        public void Format_MalformedPattern_InvokesErrorCallbackAndReturnsRawPattern()
        {
            string? capturedPattern = null;
            Exception? capturedException = null;
            var formatter = new IcuMessageFormatter(
                (pattern, ex) =>
                {
                    capturedPattern = pattern;
                    capturedException = ex;
                }
            );
            var broken = "{count, plural, one {# item}";

            var result = formatter.Format(LocaleCode.Parse("en"), broken, TextArgs.From(("count", 1)));

            Assert.That(capturedPattern, Is.EqualTo(broken));
            Assert.That(capturedException, Is.Not.Null);
            Assert.That(result, Is.EqualTo(broken));
        }

        [Test]
        public void Format_MalformedPatternWithoutCallback_ReturnsRawPattern()
        {
            var formatter = new IcuMessageFormatter();
            var broken = "{count, plural, one {# item}";

            var result = formatter.Format(LocaleCode.Parse("en"), broken, TextArgs.From(("count", 1)));

            Assert.That(result, Is.EqualTo(broken));
        }

        [Test]
        public void PseudoLocalization_TransformsWrapsAndHandlesEdgeCases()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new PseudoLocalizationFormatter(null!));

            var pseudo = new PseudoLocalizationFormatter(new IcuMessageFormatter());
            var result = pseudo.Format(LocaleCode.Parse("en"), "Hello {name}", TextArgs.From(("name", "World")));

            Assert.That(result, Does.StartWith("["));
            Assert.That(result, Does.EndWith("]"));
            Assert.That(result, Does.Contain("~"));
            Assert.That(result, Is.Not.EqualTo("Hello World"));
            Assert.That(result.Length, Is.GreaterThan("Hello World".Length));

            Assert.That(PseudoLocalizationFormatter.Pseudolocalize(string.Empty), Is.EqualTo("[]"));
            Assert.That(PseudoLocalizationFormatter.Pseudolocalize(null!), Is.EqualTo("[]"));

            var jp = PseudoLocalizationFormatter.Pseudolocalize("日本語");
            Assert.That(jp, Is.EqualTo("[日本語~]"));
        }
    }
}
