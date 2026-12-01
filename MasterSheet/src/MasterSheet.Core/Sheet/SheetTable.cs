using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MasterSheet.Core;

public readonly struct CellValue
{
    public CellValue(string? text)
    {
        Text = text;
    }

    public string? Text { get; }

    public bool IsBlank => string.IsNullOrEmpty(Text);

    public override string ToString() => Text ?? string.Empty;
}

public sealed class SheetRow
{
    public SheetRow(int sheetRowNumber, IReadOnlyList<CellValue> cells)
    {
        if (sheetRowNumber < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sheetRowNumber),
                sheetRowNumber,
                "Sheet row number must be 1-based."
            );
        }

        SheetRowNumber = sheetRowNumber;
        Cells = cells ?? throw new ArgumentNullException(nameof(cells));
    }

    public int SheetRowNumber { get; }

    public IReadOnlyList<CellValue> Cells { get; }

    public CellValue this[int columnIndex] =>
        columnIndex >= 0 && columnIndex < Cells.Count ? Cells[columnIndex] : default;
}

public sealed class SheetTable
{
    public SheetTable(string sheetName, IReadOnlyList<string> headers, IReadOnlyList<SheetRow> rows)
    {
        SheetName = sheetName ?? throw new ArgumentNullException(nameof(sheetName));
        Headers = headers ?? throw new ArgumentNullException(nameof(headers));
        Rows = rows ?? throw new ArgumentNullException(nameof(rows));
    }

    public string SheetName { get; }

    public IReadOnlyList<string> Headers { get; }

    public IReadOnlyList<SheetRow> Rows { get; }

    public static SheetTable FromRawRows(string sheetName, IList<IList<object>>? rawRows)
    {
        if (rawRows == null || rawRows.Count == 0)
        {
            return new SheetTable(sheetName, Array.Empty<string>(), Array.Empty<SheetRow>());
        }

        var headerRow = rawRows[0];
        var headers = headerRow.Select(cell => ToCellText(cell) ?? string.Empty).ToList();
        var rows = new List<SheetRow>(Math.Max(0, rawRows.Count - 1));
        for (var i = 1; i < rawRows.Count; i++)
        {
            var raw = rawRows[i];
            var cells = new List<CellValue>(headers.Count);
            for (var c = 0; c < headers.Count; c++)
            {
                var text = c < raw.Count ? ToCellText(raw[c]) : null;
                cells.Add(new CellValue(text));
            }

            if (cells.All(cell => cell.IsBlank))
            {
                continue;
            }

            rows.Add(new SheetRow(sheetRowNumber: i + 1, cells));
        }

        return new SheetTable(sheetName, headers, rows);
    }

    // Sheets の書式なし値など、文字列以外で届いたセルをパーサ前提の不変形式テキストへ寄せる。
    static string? ToCellText(object? cell) =>
        cell switch
        {
            null => null,
            string s => s,
            DateTime dt => dt.ToString("o", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => cell.ToString(),
        };

    public void EnsureHeadersMatch(MasterSchema schema)
    {
        if (schema == null)
        {
            throw new ArgumentNullException(nameof(schema));
        }

        var diff = SchemaHeaderDiff.Compare(this, schema);
        if (!diff.IsValidForImport)
        {
            throw new InvalidOperationException(
                $"Sheet '{SheetName}' headers are not valid for import ({diff.Kind}): {diff}"
            );
        }
    }
}
