using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Localization
{
    internal sealed class UnityTextTableLoaderAdapter : ITextTableDataLoader, IDisposable
    {
        private readonly ITextTableLoader _inner;
        private readonly bool _ownsInner;

        public UnityTextTableLoaderAdapter(ITextTableLoader inner, bool ownsInner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _ownsInner = ownsInner;
        }

        public async ValueTask<TextTableData?> LoadSourceTableAsync(
            string tableId,
            CancellationToken cancellationToken = default
        )
        {
            var table = await _inner.LoadSourceTableAsync(tableId, cancellationToken).ConfigureAwait(true);
            return table != null ? UnityTextTableDataFactory.FromSourceTable(table) : null;
        }

        public async ValueTask<TextTableData?> LoadTranslationTableAsync(
            string tableId,
            LocaleCode locale,
            CancellationToken cancellationToken = default
        )
        {
            var table = await _inner.LoadTranslationTableAsync(tableId, locale, cancellationToken).ConfigureAwait(true);
            return table != null ? UnityTextTableDataFactory.FromTranslationTable(table) : null;
        }

        public void ReleaseTable(string tableId, LocaleCode? locale = null)
        {
            _inner.ReleaseTable(tableId, locale);
        }

        public void Dispose()
        {
            if (_ownsInner && _inner is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}
