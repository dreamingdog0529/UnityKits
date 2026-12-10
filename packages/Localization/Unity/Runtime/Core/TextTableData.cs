using System;
using System.Collections.Generic;

namespace UnityKits.Localization
{
    public sealed class TextTableData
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

        public static TextTableData FromEntries(
            string tableId,
            LocaleCode locale,
            IEnumerable<KeyValuePair<string, string>> entries,
            bool skipEmptyValues = false
        )
        {
            if (tableId is null)
            {
                throw new ArgumentNullException(nameof(tableId));
            }

            if (entries is null)
            {
                throw new ArgumentNullException(nameof(entries));
            }

            var capacity = entries is ICollection<KeyValuePair<string, string>> collection ? collection.Count : 0;
            var map = new Dictionary<string, Entry>(capacity, StringComparer.Ordinal);
            foreach (var pair in entries)
            {
                if (string.IsNullOrEmpty(pair.Key))
                {
                    continue;
                }

                if (skipEmptyValues && string.IsNullOrWhiteSpace(pair.Value))
                {
                    continue;
                }

                var text = pair.Value ?? string.Empty;
                map[pair.Key] = new Entry(text, IcuMessageFormatter.NeedsFormatting(text));
            }

            return new TextTableData(tableId, locale, map);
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
