using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Localization
{
    public sealed class InMemoryTextTableDataLoader : ITextTableDataLoader
    {
        private readonly Dictionary<string, TextTableData> _sources = new(StringComparer.Ordinal);
        private readonly Dictionary<(string TableId, LocaleCode Locale), TextTableData> _translations = new();

        public InMemoryTextTableDataLoader AddSource(TextTableData table)
        {
            if (table is null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            if (string.IsNullOrWhiteSpace(table.TableId))
            {
                throw new ArgumentException("Table ID must not be null or whitespace.", nameof(table));
            }

            _sources[table.TableId] = table;
            return this;
        }

        public InMemoryTextTableDataLoader AddSource(
            string tableId,
            LocaleCode sourceLocale,
            IEnumerable<KeyValuePair<string, string>> entries
        )
        {
            return AddSource(TextTableData.FromEntries(tableId, sourceLocale, entries, skipEmptyValues: false));
        }

        public InMemoryTextTableDataLoader AddTranslation(TextTableData table)
        {
            if (table is null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            if (string.IsNullOrWhiteSpace(table.TableId))
            {
                throw new ArgumentException("Table ID must not be null or whitespace.", nameof(table));
            }

            if (table.Locale.IsEmpty)
            {
                throw new ArgumentException("Translation locale must not be empty.", nameof(table));
            }

            _translations[(table.TableId, table.Locale)] = table;
            return this;
        }

        public InMemoryTextTableDataLoader AddTranslation(
            string tableId,
            LocaleCode locale,
            IEnumerable<KeyValuePair<string, string>> entries
        )
        {
            return AddTranslation(TextTableData.FromEntries(tableId, locale, entries, skipEmptyValues: true));
        }

        public ValueTask<TextTableData?> LoadSourceTableAsync(
            string tableId,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(tableId) && _sources.TryGetValue(tableId, out var table))
            {
                return new ValueTask<TextTableData?>(table);
            }

            return new ValueTask<TextTableData?>((TextTableData?)null);
        }

        public ValueTask<TextTableData?> LoadTranslationTableAsync(
            string tableId,
            LocaleCode locale,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(tableId) && _translations.TryGetValue((tableId, locale), out var table))
            {
                return new ValueTask<TextTableData?>(table);
            }

            return new ValueTask<TextTableData?>((TextTableData?)null);
        }

        public void ReleaseTable(string tableId, LocaleCode? locale = null) { }
    }
}
