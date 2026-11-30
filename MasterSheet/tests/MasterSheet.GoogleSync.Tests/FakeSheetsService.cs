using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Sheets.v4.Data;

namespace MasterSheet.GoogleSync.Tests;

public sealed class FakeSheetsService : ISheetsService
{
    readonly Dictionary<string, SpreadsheetState> _spreadsheets = new(StringComparer.Ordinal);

    public int BatchUpdateCount { get; private set; }

    public int GetValuesCount { get; private set; }

    public List<SetDataValidationRequest> CapturedDataValidationRequests { get; } = new();

    public void SeedSpreadsheet(string spreadsheetId, params string[] sheetTitles)
    {
        var state = new SpreadsheetState();
        var id = 1;
        foreach (var title in sheetTitles)
        {
            state.Sheets[title] = new SheetState
            {
                SheetId = id++,
                Title = title,
                Headers = new List<string>(),
                Rows = new List<IList<object>>(),
            };
        }

        _spreadsheets[spreadsheetId] = state;
    }

    public void SeedSheetValues(
        string spreadsheetId,
        string sheetTitle,
        IList<IList<object>> values
    )
    {
        var sheet = GetSheet(spreadsheetId, sheetTitle);
        if (values.Count == 0)
        {
            sheet.Headers = new List<string>();
            sheet.Rows = new List<IList<object>>();
            return;
        }

        sheet.Headers = values[0].Select(v => v?.ToString() ?? string.Empty).ToList();
        sheet.Rows = values.Skip(1).Select(r => (IList<object>)r.ToList()).ToList();
    }

    public Task<Spreadsheet> GetSpreadsheetAsync(
        string spreadsheetId,
        CancellationToken cancellationToken
    )
    {
        var state = GetSpreadsheet(spreadsheetId);
        return Task.FromResult(
            new Spreadsheet
            {
                SpreadsheetId = spreadsheetId,
                Sheets = state
                    .Sheets.Values.Select(s => new Sheet
                    {
                        Properties = new SheetProperties { SheetId = s.SheetId, Title = s.Title },
                    })
                    .ToList(),
            }
        );
    }

    public Task<BatchUpdateSpreadsheetResponse> BatchUpdateAsync(
        string spreadsheetId,
        BatchUpdateSpreadsheetRequest request,
        CancellationToken cancellationToken
    )
    {
        BatchUpdateCount++;
        var state = GetSpreadsheet(spreadsheetId);
        var replies = new List<Response>();

        foreach (var req in request.Requests ?? Enumerable.Empty<Request>())
        {
            if (req.AddSheet != null)
            {
                var title = req.AddSheet.Properties.Title;
                var sheetId = state.NextSheetId++;
                state.Sheets[title] = new SheetState
                {
                    SheetId = sheetId,
                    Title = title,
                    Headers = new List<string>(),
                    Rows = new List<IList<object>>(),
                };
                replies.Add(
                    new Response
                    {
                        AddSheet = new AddSheetResponse
                        {
                            Properties = new SheetProperties { SheetId = sheetId, Title = title },
                        },
                    }
                );
            }
            else if (req.DeleteSheet != null)
            {
                var targetId = req.DeleteSheet.SheetId;
                var match = state.Sheets.FirstOrDefault(kv => kv.Value.SheetId == targetId);
                if (match.Key != null)
                {
                    state.Sheets.Remove(match.Key);
                }

                replies.Add(new Response());
            }
            else if (req.UpdateSheetProperties != null)
            {
                var props = req.UpdateSheetProperties.Properties;
                var match = state.Sheets.FirstOrDefault(kv => kv.Value.SheetId == props.SheetId);
                if (match.Key != null && props.Title != null)
                {
                    var sheet = match.Value;
                    state.Sheets.Remove(match.Key);
                    sheet.Title = props.Title;
                    state.Sheets[props.Title] = sheet;
                }

                replies.Add(new Response());
            }
            else if (req.UpdateCells != null)
            {
                ApplyUpdateCells(state, req.UpdateCells);
                replies.Add(new Response());
            }
            else if (req.SetDataValidation != null)
            {
                CapturedDataValidationRequests.Add(req.SetDataValidation);
                replies.Add(new Response());
            }
            else
            {
                replies.Add(new Response());
            }
        }

        return Task.FromResult(new BatchUpdateSpreadsheetResponse { Replies = replies });
    }

    public Task<ValueRange> GetValuesAsync(
        string spreadsheetId,
        string range,
        CancellationToken cancellationToken
    )
    {
        GetValuesCount++;
        var (sheetTitle, _) = ParseRange(range);
        if (
            !_spreadsheets.TryGetValue(spreadsheetId, out var state)
            || !state.Sheets.TryGetValue(sheetTitle, out var sheet)
        )
        {
            return Task.FromResult(new ValueRange { Values = null });
        }

        var values = new List<IList<object>>();
        if (sheet.Headers.Count > 0)
        {
            values.Add(sheet.Headers.Cast<object>().ToList());
            foreach (var row in sheet.Rows)
            {
                values.Add(row);
            }
        }

        return Task.FromResult(new ValueRange { Values = values.Count == 0 ? null : values });
    }

    public Task ClearValuesAsync(
        string spreadsheetId,
        string range,
        CancellationToken cancellationToken
    )
    {
        var (sheetTitle, _) = ParseRange(range);
        if (
            _spreadsheets.TryGetValue(spreadsheetId, out var state)
            && state.Sheets.TryGetValue(sheetTitle, out var sheet)
        )
        {
            sheet.Headers = new List<string>();
            sheet.Rows = new List<IList<object>>();
        }

        return Task.CompletedTask;
    }

    void ApplyUpdateCells(SpreadsheetState state, UpdateCellsRequest update)
    {
        if (update.Range == null || update.Rows == null || update.Rows.Count == 0)
        {
            return;
        }

        var sheet = state.Sheets.Values.FirstOrDefault(s => s.SheetId == update.Range.SheetId);
        if (sheet == null)
        {
            return;
        }

        var startRow = update.Range.StartRowIndex ?? 0;
        var startCol = update.Range.StartColumnIndex ?? 0;
        if (startRow == 0)
        {
            var cells = update.Rows[0].Values ?? new List<CellData>();
            EnsureHeaderCapacity(sheet, startCol + cells.Count);
            for (var i = 0; i < cells.Count; i++)
            {
                sheet.Headers[startCol + i] = cells[i].UserEnteredValue?.StringValue
                    ?? string.Empty;
            }

            return;
        }

        for (var r = 0; r < update.Rows.Count; r++)
        {
            var rowIndex = startRow - 1 + r;
            while (sheet.Rows.Count <= rowIndex)
            {
                sheet.Rows.Add(new List<object>());
            }

            var cells = update.Rows[r].Values ?? new List<CellData>();
            var row = new List<object>(sheet.Rows[rowIndex]);
            while (row.Count < startCol + cells.Count)
            {
                row.Add(string.Empty);
            }

            for (var i = 0; i < cells.Count; i++)
            {
                row[startCol + i] = CellDataToValue(cells[i]);
            }

            sheet.Rows[rowIndex] = row;
        }
    }

    static object CellDataToValue(CellData cell)
    {
        var value = cell.UserEnteredValue;
        if (value == null)
        {
            return string.Empty;
        }

        if (value.StringValue != null)
        {
            return value.StringValue;
        }

        if (value.NumberValue != null)
        {
            return value.NumberValue.Value;
        }

        if (value.BoolValue != null)
        {
            return value.BoolValue.Value;
        }

        return value.FormulaValue ?? string.Empty;
    }

    static void EnsureHeaderCapacity(SheetState sheet, int count)
    {
        while (sheet.Headers.Count < count)
        {
            sheet.Headers.Add(string.Empty);
        }
    }

    SpreadsheetState GetSpreadsheet(string spreadsheetId)
    {
        if (!_spreadsheets.TryGetValue(spreadsheetId, out var state))
        {
            throw new InvalidOperationException($"Unknown spreadsheet '{spreadsheetId}'.");
        }

        return state;
    }

    SheetState GetSheet(string spreadsheetId, string sheetTitle)
    {
        var state = GetSpreadsheet(spreadsheetId);
        if (!state.Sheets.TryGetValue(sheetTitle, out var sheet))
        {
            throw new InvalidOperationException($"Unknown sheet '{sheetTitle}'.");
        }

        return sheet;
    }

    static (string SheetTitle, string A1) ParseRange(string range)
    {
        var bang = range.IndexOf('!');
        var titlePart = bang >= 0 ? range.Substring(0, bang) : range;
        var a1 = bang >= 0 ? range.Substring(bang + 1) : string.Empty;
        titlePart = titlePart.Trim().Trim('\'');
        return (titlePart, a1);
    }

    sealed class SpreadsheetState
    {
        public Dictionary<string, SheetState> Sheets { get; } = new(StringComparer.Ordinal);
        public int NextSheetId { get; set; } = 100;
    }

    sealed class SheetState
    {
        public int SheetId { get; set; }
        public string Title { get; set; } = string.Empty;
        public List<string> Headers { get; set; } = new();
        public List<IList<object>> Rows { get; set; } = new();
    }
}
