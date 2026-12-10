using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Localization.Editor;

namespace UnityKits.Localization.Tests.EditMode
{
    public sealed class LocalizationExchangeTests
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
        public void JsonExchange_SourceAndTranslationTables_RoundTripPreservesAllFields()
        {
            var originalSource = CreateSourceTable(
                "UiCommon",
                "ja",
                ("Dialog.Confirm", "決定する", "確認ダイアログ"),
                ("Items.Count", "{count, plural, =0 {なし} other {# 個}}", "数量表示")
            );

            var sourceJson = LocalizationJsonExchange.ExportSourceTable(originalSource);
            var importedSource = CreateSourceTable(string.Empty, string.Empty);
            var importedCount = LocalizationJsonExchange.ImportSourceTable(
                importedSource,
                sourceJson,
                clearExisting: true
            );

            Assert.That(importedCount, Is.EqualTo(2));
            Assert.That(importedSource.TableId, Is.EqualTo("UiCommon"));
            Assert.That(importedSource.SourceLocale, Is.EqualTo("ja"));
            Assert.That(importedSource.Entries.Count, Is.EqualTo(2));
            Assert.That(importedSource.Entries[0].Key, Is.EqualTo("Dialog.Confirm"));
            Assert.That(importedSource.Entries[0].Text, Is.EqualTo("決定する"));
            Assert.That(importedSource.Entries[0].Comment, Is.EqualTo("確認ダイアログ"));
            Assert.That(importedSource.Entries[1].Text, Is.EqualTo("{count, plural, =0 {なし} other {# 個}}"));

            var originalTranslation = CreateTranslationTable(
                "UiCommon",
                "en-US",
                ("Dialog.Confirm", "Confirm"),
                ("Items.Count", "{count, plural, =0 {None} one {# item} other {# items}}")
            );

            var translationJson = LocalizationJsonExchange.ExportTranslationTable(originalTranslation);
            var importedTranslation = CreateTranslationTable(string.Empty, string.Empty);
            var importedTransCount = LocalizationJsonExchange.ImportTranslationTable(
                importedTranslation,
                translationJson,
                clearExisting: true
            );

            Assert.That(importedTransCount, Is.EqualTo(2));
            Assert.That(importedTranslation.TableId, Is.EqualTo("UiCommon"));
            Assert.That(importedTranslation.LocaleCode, Is.EqualTo("en-US"));
            Assert.That(
                importedTranslation.Entries[1].Text,
                Is.EqualTo("{count, plural, =0 {None} one {# item} other {# items}}")
            );
        }

        [Test]
        public void CsvExchange_Rfc4180CommasQuotesAndNewlines_RoundTripPreservesExactContent()
        {
            var originalSource = CreateSourceTable(
                "Dialog",
                "en",
                ("QuoteAndComma", "He said, \"Hello, world!\"", "Contains, comma and \"quotes\""),
                ("MultiLine", "Line 1\nLine 2\r\nLine 3", "Multi\nline comment"),
                ("Simple", "Plain text", "")
            );

            var csv = LocalizationCsvExchange.ExportSourceTable(originalSource);
            var importedSource = CreateSourceTable("Dialog", "en");
            var count = LocalizationCsvExchange.ImportSourceTable(importedSource, csv, clearExisting: true);

            Assert.That(count, Is.EqualTo(3));
            Assert.That(importedSource.Entries[0].Key, Is.EqualTo("QuoteAndComma"));
            Assert.That(importedSource.Entries[0].Text, Is.EqualTo("He said, \"Hello, world!\""));
            Assert.That(importedSource.Entries[0].Comment, Is.EqualTo("Contains, comma and \"quotes\""));
            Assert.That(importedSource.Entries[1].Key, Is.EqualTo("MultiLine"));
            Assert.That(importedSource.Entries[1].Text, Is.EqualTo("Line 1\nLine 2\r\nLine 3"));
            Assert.That(importedSource.Entries[1].Comment, Is.EqualTo("Multi\nline comment"));
            Assert.That(importedSource.Entries[2].Key, Is.EqualTo("Simple"));
            Assert.That(importedSource.Entries[2].Text, Is.EqualTo("Plain text"));
            Assert.That(importedSource.Entries[2].Comment, Is.EqualTo(string.Empty));

            var originalTranslation = CreateTranslationTable(
                "Dialog",
                "ja",
                ("QuoteAndComma", "彼は「こんにちは、世界」と言った、\"テスト\""),
                ("MultiLine", "1行目\n2行目")
            );

            var translationCsv = LocalizationCsvExchange.ExportTranslationTable(originalTranslation);
            var importedTranslation = CreateTranslationTable("Dialog", "ja");
            var transCount = LocalizationCsvExchange.ImportTranslationTable(
                importedTranslation,
                translationCsv,
                clearExisting: true
            );

            Assert.That(transCount, Is.EqualTo(2));
            Assert.That(
                importedTranslation.Entries[0].Text,
                Is.EqualTo("彼は「こんにちは、世界」と言った、\"テスト\"")
            );
            Assert.That(importedTranslation.Entries[1].Text, Is.EqualTo("1行目\n2行目"));
        }

        private TextSourceTable CreateSourceTable(
            string tableId,
            string locale,
            params (string Key, string Text, string Comment)[] entries
        )
        {
            var table = ScriptableObject.CreateInstance<TextSourceTable>();
            table.TableId = tableId;
            table.SourceLocale = locale;
            for (var i = 0; i < entries.Length; i++)
            {
                table.Entries.Add(new TextSourceEntry(entries[i].Key, entries[i].Text, entries[i].Comment));
            }

            _createdObjects.Add(table);
            return table;
        }

        private TextTranslationTable CreateTranslationTable(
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
