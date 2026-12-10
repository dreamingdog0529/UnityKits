using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Localization
{
    public interface ITextTableDataLoader
    {
        ValueTask<TextTableData?> LoadSourceTableAsync(string tableId, CancellationToken cancellationToken = default);

        ValueTask<TextTableData?> LoadTranslationTableAsync(
            string tableId,
            LocaleCode locale,
            CancellationToken cancellationToken = default
        );

        void ReleaseTable(string tableId, LocaleCode? locale = null);
    }
}
