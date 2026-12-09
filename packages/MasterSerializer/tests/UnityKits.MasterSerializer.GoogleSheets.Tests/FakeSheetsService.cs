using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Sheets.v4.Data;

namespace UnityKits.MasterSerializer.GoogleSheets.Tests;

internal sealed class FakeSheetsService : ISheetsService
{
    readonly Dictionary<string, List<Sheet>> _sheetsBySpreadsheet = new();
    readonly Dictionary<(string SpreadsheetId, string SheetTitle), List<IList<object>>> _values = new();
    int _nextSheetId = 1;

    public List<BatchUpdateSpreadsheetRequest> RecordedBatchUpdates { get; } = new();
    public bool Disposed { get; private set; }

    public void SeedSpreadsheet(string spreadsheetId, params string[] sheetTitles)
    {
        var list = new List<Sheet>();
        foreach (var title in sheetTitles)
        {
            list.Add(
                new Sheet
                {
                    Properties = new SheetProperties { SheetId = _nextSheetId++, Title = title },
                }
            );
        }

        _sheetsBySpreadsheet[spreadsheetId] = list;
    }

    public void SeedSheetValues(string spreadsheetId, string sheetTitle, List<IList<object>> rows)
    {
        _values[(spreadsheetId, sheetTitle)] = rows;
    }

    public Task<Spreadsheet> GetSpreadsheetAsync(string spreadsheetId, CancellationToken cancellationToken)
    {
        if (!_sheetsBySpreadsheet.TryGetValue(spreadsheetId, out var sheets))
        {
            sheets = new List<Sheet>();
            _sheetsBySpreadsheet[spreadsheetId] = sheets;
        }

        return Task.FromResult(new Spreadsheet { SpreadsheetId = spreadsheetId, Sheets = new List<Sheet>(sheets) });
    }

    public Task<BatchUpdateSpreadsheetResponse> BatchUpdateAsync(
        string spreadsheetId,
        BatchUpdateSpreadsheetRequest request,
        CancellationToken cancellationToken
    )
    {
        RecordedBatchUpdates.Add(request);
        if (!_sheetsBySpreadsheet.TryGetValue(spreadsheetId, out var sheets))
        {
            sheets = new List<Sheet>();
            _sheetsBySpreadsheet[spreadsheetId] = sheets;
        }

        var replies = new List<Response>();
        foreach (var req in request.Requests ?? Enumerable.Empty<Request>())
        {
            if (req.AddSheet != null)
            {
                var id = _nextSheetId++;
                var props = new SheetProperties
                {
                    SheetId = id,
                    Title = req.AddSheet.Properties.Title,
                    GridProperties = req.AddSheet.Properties.GridProperties,
                };
                sheets.Add(new Sheet { Properties = props });
                replies.Add(new Response { AddSheet = new AddSheetResponse { Properties = props } });
            }
            else if (req.DeleteSheet != null)
            {
                var removed = sheets.FirstOrDefault(s => s.Properties.SheetId == req.DeleteSheet.SheetId);
                if (removed != null)
                {
                    _values.Remove((spreadsheetId, removed.Properties.Title));
                    sheets.Remove(removed);
                }

                replies.Add(new Response());
            }
            else if (req.UpdateSheetProperties != null)
            {
                var target = sheets.FirstOrDefault(s =>
                    s.Properties.SheetId == req.UpdateSheetProperties.Properties.SheetId
                );
                if (target != null && !string.IsNullOrEmpty(req.UpdateSheetProperties.Properties.Title))
                {
                    var oldTitle = target.Properties.Title;
                    var newTitle = req.UpdateSheetProperties.Properties.Title;
                    if (!string.Equals(oldTitle, newTitle, StringComparison.Ordinal))
                    {
                        if (_values.TryGetValue((spreadsheetId, oldTitle), out var existingValues))
                        {
                            _values.Remove((spreadsheetId, oldTitle));
                            _values[(spreadsheetId, newTitle)] = existingValues;
                        }

                        target.Properties.Title = newTitle;
                    }
                }

                replies.Add(new Response());
            }
            else if (req.UpdateCells != null && req.UpdateCells.Rows != null)
            {
                var target = sheets.FirstOrDefault(s => s.Properties.SheetId == req.UpdateCells.Range?.SheetId);
                if (target != null)
                {
                    ApplyUpdateCells(spreadsheetId, target.Properties.Title, req.UpdateCells);
                }

                replies.Add(new Response());
            }
            else
            {
                replies.Add(new Response());
            }
        }

        return Task.FromResult(new BatchUpdateSpreadsheetResponse { Replies = replies });
    }

    public Task<ValueRange> GetValuesAsync(string spreadsheetId, string range, CancellationToken cancellationToken)
    {
        var title = ExtractSheetTitle(range);
        if (_values.TryGetValue((spreadsheetId, title), out var rows))
        {
            return Task.FromResult(new ValueRange { Values = rows });
        }

        return Task.FromResult(new ValueRange { Values = new List<IList<object>>() });
    }

    public Task ClearValuesAsync(string spreadsheetId, string range, CancellationToken cancellationToken)
    {
        var title = ExtractSheetTitle(range);
        _values.Remove((spreadsheetId, title));
        return Task.CompletedTask;
    }

    public void Dispose() => Disposed = true;

    void ApplyUpdateCells(string spreadsheetId, string title, UpdateCellsRequest update)
    {
        if (!_values.TryGetValue((spreadsheetId, title), out var grid))
        {
            grid = new List<IList<object>>();
            _values[(spreadsheetId, title)] = grid;
        }

        var startRow = update.Range?.StartRowIndex ?? 0;
        var startCol = update.Range?.StartColumnIndex ?? 0;

        for (var r = 0; r < update.Rows.Count; r++)
        {
            var targetRowIdx = startRow + r;
            while (grid.Count <= targetRowIdx)
            {
                grid.Add(new List<object>());
            }

            var rowValues = update.Rows[r].Values ?? new List<CellData>();
            var targetRow = grid[targetRowIdx];
            for (var c = 0; c < rowValues.Count; c++)
            {
                var targetColIdx = startCol + c;
                while (targetRow.Count <= targetColIdx)
                {
                    targetRow.Add(string.Empty);
                }

                targetRow[targetColIdx] = rowValues[c].UserEnteredValue?.StringValue ?? string.Empty;
            }
        }
    }

    static string ExtractSheetTitle(string range)
    {
        var bang = range.IndexOf('!');
        var part = bang >= 0 ? range.Substring(0, bang) : range;
        if (part.Length >= 2 && part[0] == '\'' && part[^1] == '\'')
        {
            return part.Substring(1, part.Length - 2).Replace("''", "'", StringComparison.Ordinal);
        }

        return part;
    }
}
