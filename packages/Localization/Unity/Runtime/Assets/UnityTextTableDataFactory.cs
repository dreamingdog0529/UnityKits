using System;
using System.Collections.Generic;

namespace UnityKits.Localization
{
    internal static class UnityTextTableDataFactory
    {
        public static TextTableData FromSourceTable(TextSourceTable sourceTable)
        {
            if (sourceTable == null)
            {
                throw new ArgumentNullException(nameof(sourceTable));
            }

            var tableId = sourceTable.ResolvedTableId;
            LocaleCode.TryParse(sourceTable.SourceLocale, out var locale);

            var entries = new List<KeyValuePair<string, string>>(sourceTable.Entries.Count);
            for (var i = 0; i < sourceTable.Entries.Count; i++)
            {
                var item = sourceTable.Entries[i];
                if (item is null || string.IsNullOrEmpty(item.Key))
                {
                    continue;
                }

                entries.Add(new KeyValuePair<string, string>(item.Key, item.Text ?? string.Empty));
            }

            return TextTableData.FromEntries(tableId, locale, entries, skipEmptyValues: false);
        }

        public static TextTableData FromTranslationTable(TextTranslationTable translationTable)
        {
            if (translationTable == null)
            {
                throw new ArgumentNullException(nameof(translationTable));
            }

            var tableId = translationTable.ResolvedTableId;
            LocaleCode.TryParse(translationTable.LocaleCode, out var locale);

            var entries = new List<KeyValuePair<string, string>>(translationTable.Entries.Count);
            for (var i = 0; i < translationTable.Entries.Count; i++)
            {
                var item = translationTable.Entries[i];
                if (item is null || string.IsNullOrEmpty(item.Key) || string.IsNullOrWhiteSpace(item.Text))
                {
                    continue;
                }

                entries.Add(new KeyValuePair<string, string>(item.Key, item.Text));
            }

            return TextTableData.FromEntries(tableId, locale, entries, skipEmptyValues: true);
        }
    }
}
