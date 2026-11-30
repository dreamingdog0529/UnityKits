namespace MasterSheet.GoogleSync;

public sealed class SheetTemplateOptions
{
    /// <summary>
    /// ヘッダーの下に用意するデータ行の数のデフォルトです（シート表示では2行目から 1+DataRowCount 行目までです）。
    /// GridRange の終わりのインデックスは <c>1 + DataRowCount</c> で、その行自体は含みません。COUNTIF も同じ最後の行番号を使います。
    /// </summary>
    public const int DefaultDataRowCount = 100;

    public int DataRowCount { get; set; } = DefaultDataRowCount;

    public static SheetTemplateOptions Default { get; } = new();

    public int NormalizedDataRowCount
        => DataRowCount < 1 ? DefaultDataRowCount : DataRowCount;

    /// <summary>
    /// Sheets の <c>GridRange</c> 用の、終わりの行インデックスです（その行自体は含みません）。データは行インデックス1から始まります（ヘッダーは0です）。
    /// COUNTIF の範囲で使う、1から始まる最後のシート行でもあります（例: <c>$A$2:$A${EndDataRowIndexExclusive}</c>）。
    /// <see cref="DefaultDataRowCount"/> の場合は101になります（シートでは2行目から101行目までです）。
    /// </summary>
    public int EndDataRowIndexExclusive => NormalizedDataRowCount + 1;
}
