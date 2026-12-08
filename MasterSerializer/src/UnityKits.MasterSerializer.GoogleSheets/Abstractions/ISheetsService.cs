using System;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Sheets.v4.Data;

namespace UnityKits.MasterSerializer.GoogleSheets;

internal interface ISheetsService : IDisposable
{
    Task<Spreadsheet> GetSpreadsheetAsync(string spreadsheetId, CancellationToken cancellationToken);

    Task<BatchUpdateSpreadsheetResponse> BatchUpdateAsync(
        string spreadsheetId,
        BatchUpdateSpreadsheetRequest request,
        CancellationToken cancellationToken
    );

    Task<ValueRange> GetValuesAsync(string spreadsheetId, string range, CancellationToken cancellationToken);

    Task ClearValuesAsync(string spreadsheetId, string range, CancellationToken cancellationToken);
}
