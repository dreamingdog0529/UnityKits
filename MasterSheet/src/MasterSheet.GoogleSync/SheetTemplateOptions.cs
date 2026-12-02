namespace UnityKits.MasterSheet.GoogleSync;

public sealed class SheetTemplateOptions
{
    public const int DefaultDataRowCount = 100;

    public int DataRowCount { get; set; } = DefaultDataRowCount;

    public static SheetTemplateOptions Default { get; } = new();

    public int NormalizedDataRowCount => DataRowCount < 1 ? DefaultDataRowCount : DataRowCount;

    public int EndDataRowIndexExclusive => NormalizedDataRowCount + 1;
}
