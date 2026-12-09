using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.MasterSerializer.Editor
{
    internal interface IGoogleSheetsEditorBackend
    {
        Task<IReadOnlyList<TemplateSyncResult>> SyncTemplatesAsync(
            MasterDataImportSettings settings,
            IReadOnlyList<IMasterRegistry> registries,
            TemplateSyncMode mode,
            IProgress<string>? progress,
            CancellationToken cancellationToken
        );

        Task<(IReadOnlyList<MasterNamespaceSource> Sources, IDisposable Lease)> CreateSourcesAsync(
            MasterDataImportSettings settings,
            IReadOnlyList<IMasterRegistry> registries,
            CancellationToken cancellationToken
        );
    }
}
