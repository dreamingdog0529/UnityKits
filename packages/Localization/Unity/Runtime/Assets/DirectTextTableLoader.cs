using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Localization
{
    public sealed class DirectTextTableLoader : ITextTableLoader
    {
        private readonly Dictionary<string, TextSourceTable> _sourceTables;
        private readonly Dictionary<(string TableId, LocaleCode Locale), TextTranslationTable> _translationTables;

        public DirectTextTableLoader(TextTableCatalog catalog)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException(nameof(catalog));
            }

            _sourceTables = new Dictionary<string, TextSourceTable>(StringComparer.Ordinal);
            for (var i = 0; i < catalog.SourceTables.Count; i++)
            {
                var table = catalog.SourceTables[i];
                if (table != null && !string.IsNullOrEmpty(table.ResolvedTableId))
                {
                    _sourceTables[table.ResolvedTableId] = table;
                }
            }

            _translationTables = new Dictionary<(string TableId, LocaleCode Locale), TextTranslationTable>();
            for (var i = 0; i < catalog.TranslationTables.Count; i++)
            {
                var table = catalog.TranslationTables[i];
                if (
                    table != null
                    && !string.IsNullOrEmpty(table.ResolvedTableId)
                    && LocaleCode.TryParse(table.LocaleCode, out var locale)
                )
                {
                    _translationTables[(table.ResolvedTableId, locale)] = table;
                }
            }
        }

        public ValueTask<TextSourceTable?> LoadSourceTableAsync(
            string tableId,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            _sourceTables.TryGetValue(tableId, out var table);
            return new ValueTask<TextSourceTable?>(table);
        }

        public ValueTask<TextTranslationTable?> LoadTranslationTableAsync(
            string tableId,
            LocaleCode locale,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            _translationTables.TryGetValue((tableId, locale), out var table);
            return new ValueTask<TextTranslationTable?>(table);
        }

        public void ReleaseTable(string tableId, LocaleCode? locale = null) { }
    }
}
