using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Localization
{
    public interface ITextTableLoader
    {
        ValueTask<TextSourceTable?> LoadSourceTableAsync(string tableId, CancellationToken cancellationToken = default);

        ValueTask<TextTranslationTable?> LoadTranslationTableAsync(
            string tableId,
            LocaleCode locale,
            CancellationToken cancellationToken = default
        );

        void ReleaseTable(string tableId, LocaleCode? locale = null);
    }
}
