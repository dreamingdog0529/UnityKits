namespace UnityKits.MasterSerializer.GoogleSheets;

public sealed record GoogleSheetTemplateOptions(
    int DataRowCount = GoogleSheetTemplateOptions.DefaultDataRowCount,
    bool FreezeHeaderRow = true,
    bool ApplyDataValidation = true,
    bool ApplyConditionalFormatting = true,
    bool ApplyHeaderNotes = true
)
{
    public const int DefaultDataRowCount = 100;

    public static GoogleSheetTemplateOptions Default { get; } = new();

    internal int NormalizedDataRowCount => DataRowCount < 1 ? DefaultDataRowCount : DataRowCount;

    internal int EndDataRowIndexExclusive => NormalizedDataRowCount + 1;
}
