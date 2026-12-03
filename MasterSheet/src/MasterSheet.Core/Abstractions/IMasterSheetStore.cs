using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.MasterSheet.Core;

public enum PrepareTemplateMode
{
    CreateOnly,

    SkipIfExists,

    AppendMissingColumns,

    Rebuild,
}

public sealed class PrepareTemplateOptions
{
    public PrepareTemplateMode Mode { get; set; } = PrepareTemplateMode.CreateOnly;

    public static PrepareTemplateOptions Default { get; } = new();

    public static PrepareTemplateOptions Skip { get; } = new() { Mode = PrepareTemplateMode.SkipIfExists };

    public static PrepareTemplateOptions AppendMissing { get; } = new() { Mode = PrepareTemplateMode.AppendMissingColumns };

    public static PrepareTemplateOptions Rebuild { get; } = new() { Mode = PrepareTemplateMode.Rebuild };
}

public interface IMasterSheetStore
{
    Task<string> PrepareTemplateAsync(MasterSchema schema, PrepareTemplateOptions? options = null, CancellationToken cancellationToken = default);

    Task<SheetTable> DownloadAsync(MasterSchema schema, CancellationToken cancellationToken = default);
}
