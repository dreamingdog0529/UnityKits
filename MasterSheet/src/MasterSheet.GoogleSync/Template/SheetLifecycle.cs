using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Sheets.v4.Data;

namespace MasterSheet.GoogleSync;

public static class SheetLifecycle
{
    public static async Task<bool> SheetExistsAsync(
        ISheetsService sheets,
        string spreadsheetId,
        string sheetTitle,
        CancellationToken cancellationToken
    )
    {
        var spreadsheet = await sheets
            .GetSpreadsheetAsync(spreadsheetId, cancellationToken)
            .ConfigureAwait(false);
        return spreadsheet.Sheets != null
            && spreadsheet.Sheets.Any(s => s.Properties.Title == sheetTitle);
    }

    public static async Task DeleteSheetAsync(
        ISheetsService sheets,
        string spreadsheetId,
        string sheetTitle,
        CancellationToken cancellationToken
    )
    {
        var spreadsheet = await sheets
            .GetSpreadsheetAsync(spreadsheetId, cancellationToken)
            .ConfigureAwait(false);
        var sheetList = spreadsheet.Sheets ?? new List<Sheet>();
        var target = sheetList.FirstOrDefault(s => s.Properties.Title == sheetTitle)
            ?? throw new InvalidOperationException($"Sheet '{sheetTitle}' was not found.");

        if (sheetList.Count <= 1)
        {
            // スプレッドシートには最低1つシートが要るので、消すのではなく中身を空にします。
            await sheets
                .ClearValuesAsync(spreadsheetId, $"'{sheetTitle}'", cancellationToken)
                .ConfigureAwait(false);
            var clearFormats = new BatchUpdateSpreadsheetRequest
            {
                Requests = new List<Request>
                {
                    new Request
                    {
                        UpdateCells = new UpdateCellsRequest
                        {
                            Range = new GridRange { SheetId = target.Properties.SheetId },
                            Fields = "userEnteredValue,note,userEnteredFormat,dataValidation",
                        },
                    },
                },
            };
            await sheets
                .BatchUpdateAsync(spreadsheetId, clearFormats, cancellationToken)
                .ConfigureAwait(false);

            // いったん名前を変えておいて、Create が元の名前で作り直せるようにします。
            var rename = new BatchUpdateSpreadsheetRequest
            {
                Requests = new List<Request>
                {
                    new Request
                    {
                        UpdateSheetProperties = new UpdateSheetPropertiesRequest
                        {
                            Properties = new SheetProperties
                            {
                                SheetId = target.Properties.SheetId,
                                Title = $"__mastersheet_deleted_{Guid.NewGuid():N}",
                            },
                            Fields = "title",
                        },
                    },
                },
            };
            await sheets
                .BatchUpdateAsync(spreadsheetId, rename, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var deleteRequest = new BatchUpdateSpreadsheetRequest
        {
            Requests = new List<Request>
            {
                new Request
                {
                    DeleteSheet = new DeleteSheetRequest { SheetId = target.Properties.SheetId },
                },
            },
        };
        await sheets
            .BatchUpdateAsync(spreadsheetId, deleteRequest, cancellationToken)
            .ConfigureAwait(false);
    }

    public static async Task RemoveEmptyDefaultSheetsAsync(
        ISheetsService sheets,
        string spreadsheetId,
        CancellationToken cancellationToken
    )
    {
        var spreadsheet = await sheets
            .GetSpreadsheetAsync(spreadsheetId, cancellationToken)
            .ConfigureAwait(false);
        var sheetList = spreadsheet.Sheets;
        if (sheetList == null)
        {
            return;
        }

        var remainingCount = sheetList.Count;
        foreach (var sheet in sheetList)
        {
            if (remainingCount <= 1)
            {
                break;
            }

            var valueRange = await sheets
                .GetValuesAsync(spreadsheetId, $"'{sheet.Properties.Title}'", cancellationToken)
                .ConfigureAwait(false);
            if (valueRange.Values is { Count: > 0 })
            {
                continue;
            }

            var deleteRequest = new BatchUpdateSpreadsheetRequest
            {
                Requests = new List<Request>
                {
                    new Request
                    {
                        DeleteSheet = new DeleteSheetRequest { SheetId = sheet.Properties.SheetId },
                    },
                },
            };
            await sheets
                .BatchUpdateAsync(spreadsheetId, deleteRequest, cancellationToken)
                .ConfigureAwait(false);
            remainingCount--;
        }
    }
}
