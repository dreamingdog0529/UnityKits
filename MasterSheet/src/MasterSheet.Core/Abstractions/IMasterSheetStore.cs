using System.Threading;
using System.Threading.Tasks;

namespace MasterSheet.Core;

public enum EnsureTemplateMode
{
    CreateOnly,

    SkipIfExists,

    EnsureHeaders,

    RebuildTemplate,
}

public sealed class EnsureTemplateOptions
{
    public EnsureTemplateMode Mode { get; set; } = EnsureTemplateMode.CreateOnly;

    public static EnsureTemplateOptions Default { get; } = new();

    public static EnsureTemplateOptions Skip { get; } =
        new() { Mode = EnsureTemplateMode.SkipIfExists };

    public static EnsureTemplateOptions Headers { get; } =
        new() { Mode = EnsureTemplateMode.EnsureHeaders };

    public static EnsureTemplateOptions Rebuild { get; } =
        new() { Mode = EnsureTemplateMode.RebuildTemplate };
}

public interface IMasterSheetStore
{
    Task<string> EnsureTemplateAsync(
        MasterSchema schema,
        EnsureTemplateOptions? options = null,
        CancellationToken cancellationToken = default
    );

    Task<SheetTable> DownloadAsync(
        MasterSchema schema,
        CancellationToken cancellationToken = default
    );
}
