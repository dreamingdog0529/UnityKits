using System;
using System.Collections.Generic;

namespace UnityKits.Localization
{
    internal sealed class TextTableData
    {
        public static readonly TextTableData Empty = new(
            string.Empty,
            LocaleCode.Empty,
            new Dictionary<string, Entry>(0)
        );

        private readonly Dictionary<string, Entry> _entries;

        public readonly struct Entry
        {
            public Entry(string text, bool needsFormatting)
            {
                Text = text;
                NeedsFormatting = needsFormatting;
            }

            public string Text { get; }

            public bool NeedsFormatting { get; }
        }

        private TextTableData(string tableId, LocaleCode locale, Dictionary<string, Entry> entries)
        {
            TableId = tableId;
            Locale = locale;
            _entries = entries;
        }

        public string TableId { get; }

        public LocaleCode Locale { get; }

        public int Count => _entries.Count;

        public static TextTableData FromSourceTable(TextSourceTable sourceTable)
        {
            if (sourceTable == null)
            {
                throw new ArgumentNullException(nameof(sourceTable));
            }

            var tableId = sourceTable.ResolvedTableId;
            LocaleCode.TryParse(sourceTable.SourceLocale, out var locale);

            var entries = new Dictionary<string, Entry>(sourceTable.Entries.Count, StringComparer.Ordinal);
            for (var i = 0; i < sourceTable.Entries.Count; i++)
            {
                var item = sourceTable.Entries[i];
                if (item is null || string.IsNullOrEmpty(item.Key))
                {
                    continue;
                }

                var text = item.Text ?? string.Empty;
                entries[item.Key] = new Entry(text, IcuMessageFormatter.NeedsFormatting(text));
            }

            return new TextTableData(tableId, locale, entries);
        }

        public static TextTableData FromTranslationTable(TextTranslationTable translationTable)
        {
            if (translationTable == null)
            {
                throw new ArgumentNullException(nameof(translationTable));
            }

            var tableId = translationTable.ResolvedTableId;
            LocaleCode.TryParse(translationTable.LocaleCode, out var locale);

            var entries = new Dictionary<string, Entry>(translationTable.Entries.Count, StringComparer.Ordinal);
            for (var i = 0; i < translationTable.Entries.Count; i++)
            {
                var item = translationTable.Entries[i];
                if (item is null || string.IsNullOrEmpty(item.Key) || string.IsNullOrWhiteSpace(item.Text))
                {
                    continue;
                }

                entries[item.Key] = new Entry(item.Text, IcuMessageFormatter.NeedsFormatting(item.Text));
            }

            return new TextTableData(tableId, locale, entries);
        }

        public bool TryGet(string key, out string text, out bool needsFormatting)
        {
            if (!string.IsNullOrEmpty(key) && _entries.TryGetValue(key, out var entry))
            {
                text = entry.Text;
                needsFormatting = entry.NeedsFormatting;
                return true;
            }

            text = string.Empty;
            needsFormatting = false;
            return false;
        }
    }
}
