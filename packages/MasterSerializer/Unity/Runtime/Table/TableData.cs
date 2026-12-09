using System;
using System.Collections.Generic;
using System.Globalization;

namespace UnityKits.MasterSerializer;

public readonly record struct CellValue
{
    readonly string? _rawText;

    public CellValue(string? rawText)
    {
        _rawText = rawText ?? string.Empty;
    }

    public string RawText => _rawText ?? string.Empty;

    public bool IsBlank => string.IsNullOrEmpty(_rawText);

    public override string ToString() => RawText;
}

public readonly struct TableRow
{
    const int FirstRowNumber = 1;

    readonly IReadOnlyList<CellValue>? _cells;

    public TableRow(int rowNumber, IReadOnlyList<CellValue> cells)
    {
        if (rowNumber < FirstRowNumber)
        {
            throw new ArgumentOutOfRangeException(nameof(rowNumber), rowNumber, "Row number must be 1-based.");
        }

        RowNumber = rowNumber;
        _cells = cells ?? throw new ArgumentNullException(nameof(cells));
    }

    public int RowNumber { get; }

    public IReadOnlyList<CellValue> Cells => _cells ?? Array.Empty<CellValue>();

    public CellValue this[int columnIndex]
    {
        get
        {
            var cells = _cells;
            return cells != null && (uint)columnIndex < (uint)cells.Count ? cells[columnIndex] : default;
        }
    }
}

public sealed class TableData
{
    const int HeaderRowOffset = 1;

    public TableData(string tableName, IReadOnlyList<string> headers, IReadOnlyList<TableRow> rows)
    {
        TableName = tableName ?? throw new ArgumentNullException(nameof(tableName));
        Headers = headers ?? throw new ArgumentNullException(nameof(headers));
        Rows = rows ?? throw new ArgumentNullException(nameof(rows));
    }

    public string TableName { get; }

    public IReadOnlyList<string> Headers { get; }

    public IReadOnlyList<TableRow> Rows { get; }

    public static TableData FromRawRows(string tableName, IList<IList<object>>? rawRows)
    {
        if (tableName == null)
        {
            throw new ArgumentNullException(nameof(tableName));
        }

        if (rawRows == null || rawRows.Count == 0)
        {
            return new TableData(tableName, Array.Empty<string>(), Array.Empty<TableRow>());
        }

        var headerRow = rawRows[0];
        var headers = new string[headerRow.Count];
        for (var i = 0; i < headerRow.Count; i++)
        {
            headers[i] = ToCellText(headerRow[i]);
        }

        var rows = new List<TableRow>(Math.Max(0, rawRows.Count - HeaderRowOffset));
        for (var r = HeaderRowOffset; r < rawRows.Count; r++)
        {
            var raw = rawRows[r];
            var cells = new CellValue[headers.Length];
            var allBlank = true;
            for (var c = 0; c < headers.Length; c++)
            {
                var cell = c < raw.Count ? new CellValue(ToCellText(raw[c])) : default;
                cells[c] = cell;
                if (!cell.IsBlank)
                {
                    allBlank = false;
                }
            }

            if (allBlank)
            {
                continue;
            }

            rows.Add(new TableRow(rowNumber: r + HeaderRowOffset, cells));
        }

        return new TableData(tableName, headers, rows);
    }

    static string ToCellText(object? cell) =>
        cell switch
        {
            null => string.Empty,
            string s => s,
            DateTime dt => dt.ToString("o", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => cell.ToString() ?? string.Empty,
        };
}
