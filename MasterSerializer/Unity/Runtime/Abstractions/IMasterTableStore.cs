using System.Threading;
using System.Threading.Tasks;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer;

public enum TemplateSyncMode
{
    CreateOnly,
    SkipIfExists,
    AppendMissing,
    Rebuild,
}

public enum TemplateSyncAction
{
    Created,
    Skipped,
    ColumnsAppended,
    Rebuilt,
    UpToDate,
}

public readonly record struct TemplateSyncResult(
    string TableName,
    TemplateSyncAction Action,
    string Location,
    int AddedColumnCount = 0
);

public interface IMasterTableStore
{
    Task<TemplateSyncResult> SyncTemplateAsync(
        MasterSchema schema,
        TemplateSyncMode mode = TemplateSyncMode.SkipIfExists,
        CancellationToken cancellationToken = default
    );

    Task<TableData> ReadTableAsync(MasterSchema schema, CancellationToken cancellationToken = default);
}
