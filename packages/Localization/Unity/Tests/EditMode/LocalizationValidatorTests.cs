using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Localization.Editor;

namespace UnityKits.Localization.Tests.EditMode
{
    public sealed class LocalizationValidatorTests
    {
        private readonly List<UnityEngine.Object> _createdObjects = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _createdObjects.Count; i++)
            {
                if (_createdObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                }
            }

            _createdObjects.Clear();
        }

        [Test]
        public void IcuPlaceholderExtractor_NestedSelectPluralAndOrdinal_ExtractsAllVariables()
        {
            var pattern =
                "{gender, select, female {{count, plural, =0 {{name} has no items} one {{name} has # item} other {{name} has # items}}} other {{rank, selectordinal, one {#st} two {#nd} few {#rd} other {#th}} for {name}}}";

            var result = IcuPlaceholderExtractor.Parse(pattern);

            Assert.That(result.IsValid, Is.True);
            Assert.That(result.Placeholders, Is.EquivalentTo(new[] { "count", "gender", "name", "rank" }));
        }

        [Test]
        public void IcuPlaceholderExtractor_MalformedPatterns_ReportsInvalid()
        {
            var unbalanced = IcuPlaceholderExtractor.Parse("Hello {name");
            Assert.That(unbalanced.IsValid, Is.False);
            Assert.That(unbalanced.ErrorMessage, Is.Not.Null.And.Not.Empty);

            var missingOther = IcuPlaceholderExtractor.Parse("{count, plural, one {# item}}");
            Assert.That(missingOther.IsValid, Is.False);

            var unknownFormatter = IcuPlaceholderExtractor.Parse("{value, nonexistent, foo}");
            Assert.That(unknownFormatter.IsValid, Is.False);
        }

        [Test]
        public void Validate_DetectsMissingExtraDuplicateMismatchAndSyntaxErrors()
        {
            var source = CreateSource(
                "UiCommon",
                "ja",
                ("Greeting", "こんにちは {name} さん"),
                ("ItemCount", "{count, plural, other {# 個}}"),
                ("Untranslated", "未訳テスト"),
                ("BrokenSource", "{broken, plural, one {#}"),
                ("DupKey", "最初"),
                ("DupKey", "重複")
            );

            var en = CreateTranslation(
                "UiCommon",
                "en",
                ("Greeting", "Hello {user}!"),
                ("ItemCount", "{count, plural, one {# item}"),
                ("ExtraKey", "Leftover"),
                ("DupKey", "First")
            );
            en.SourceTable = source;

            var report = LocalizationValidator.Validate(source, new[] { en });

            Assert.That(report.HasErrors, Is.True);
            Assert.That(report.HasWarnings, Is.True);
            Assert.That(
                report.Issues.Any(i => i.Kind == ValidationIssueKind.DuplicateKey && i.Key == "DupKey"),
                Is.True
            );
            Assert.That(
                report.Issues.Any(i => i.Kind == ValidationIssueKind.PlaceholderMismatch && i.Key == "Greeting"),
                Is.True
            );
            Assert.That(
                report.Issues.Any(i => i.Kind == ValidationIssueKind.InvalidIcuSyntax && i.Key == "BrokenSource"),
                Is.True
            );
            Assert.That(
                report.Issues.Any(i => i.Kind == ValidationIssueKind.InvalidIcuSyntax && i.Key == "ItemCount"),
                Is.True
            );
            Assert.That(
                report.Issues.Any(i => i.Kind == ValidationIssueKind.MissingTranslation && i.Key == "Untranslated"),
                Is.True
            );
            Assert.That(
                report.Issues.Any(i => i.Kind == ValidationIssueKind.ExtraTranslationKey && i.Key == "ExtraKey"),
                Is.True
            );
        }

        [Test]
        public void TranslationSyncUtility_AddsMissingKeysPreservesExistingAndOptionallyRemovesExtra()
        {
            var source = CreateSource(
                "UiCommon",
                "ja",
                ("Confirm", "決定"),
                ("Cancel", "キャンセル"),
                ("Retry", "リトライ")
            );
            var en = CreateTranslation("UiCommon", "en", ("Confirm", "Confirm"), ("Obsolete", "Old text"));

            var keepExtraResult = TranslationSyncUtility.Sync(source, en, removeExtraKeys: false);

            Assert.That(keepExtraResult.AddedCount, Is.EqualTo(2));
            Assert.That(keepExtraResult.RemovedCount, Is.EqualTo(0));
            Assert.That(keepExtraResult.PreservedCount, Is.EqualTo(2));
            Assert.That(en.SourceTable, Is.EqualTo(source));
            Assert.That(en.Entries.Single(e => e.Key == "Confirm").Text, Is.EqualTo("Confirm"));
            Assert.That(en.Entries.Single(e => e.Key == "Cancel").Text, Is.EqualTo(string.Empty));
            Assert.That(en.Entries.Single(e => e.Key == "Retry").Text, Is.EqualTo(string.Empty));
            Assert.That(en.Entries.Any(e => e.Key == "Obsolete"), Is.True);

            var removeExtraResult = TranslationSyncUtility.Sync(source, en, removeExtraKeys: true);

            Assert.That(removeExtraResult.AddedCount, Is.EqualTo(0));
            Assert.That(removeExtraResult.RemovedCount, Is.EqualTo(1));
            Assert.That(en.Entries.Any(e => e.Key == "Obsolete"), Is.False);
            Assert.That(en.Entries.Single(e => e.Key == "Confirm").Text, Is.EqualTo("Confirm"));
        }

        private TextSourceTable CreateSource(string tableId, string locale, params (string Key, string Text)[] entries)
        {
            var table = ScriptableObject.CreateInstance<TextSourceTable>();
            table.TableId = tableId;
            table.SourceLocale = locale;
            for (var i = 0; i < entries.Length; i++)
            {
                table.Entries.Add(new TextSourceEntry(entries[i].Key, entries[i].Text));
            }

            _createdObjects.Add(table);
            return table;
        }

        private TextTranslationTable CreateTranslation(
            string tableId,
            string locale,
            params (string Key, string Text)[] entries
        )
        {
            var table = ScriptableObject.CreateInstance<TextTranslationTable>();
            table.TableId = tableId;
            table.LocaleCode = locale;
            for (var i = 0; i < entries.Length; i++)
            {
                table.Entries.Add(new TextTranslationEntry(entries[i].Key, entries[i].Text));
            }

            _createdObjects.Add(table);
            return table;
        }
    }
}
