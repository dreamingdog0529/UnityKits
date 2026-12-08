using System;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Sheets.v4;
using Google.Apis.Sheets.v4.Data;

namespace UnityKits.MasterSerializer.GoogleSheets;

internal sealed class GoogleSheetsServiceAdapter : ISheetsService
{
    readonly SheetsService _service;
    readonly bool _ownsService;

    public GoogleSheetsServiceAdapter(SheetsService service, bool ownsService = false)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _ownsService = ownsService;
    }

    public async Task<Spreadsheet> GetSpreadsheetAsync(string spreadsheetId, CancellationToken cancellationToken)
    {
        var request = _service.Spreadsheets.Get(spreadsheetId);
        request.Fields = "spreadsheetId,sheets(properties(sheetId,title,gridProperties))";
        return await request.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<BatchUpdateSpreadsheetResponse> BatchUpdateAsync(
        string spreadsheetId,
        BatchUpdateSpreadsheetRequest request,
        CancellationToken cancellationToken
    ) =>
        await _service
            .Spreadsheets.BatchUpdate(request, spreadsheetId)
            .ExecuteAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<ValueRange> GetValuesAsync(
        string spreadsheetId,
        string range,
        CancellationToken cancellationToken
    )
    {
        var request = _service.Spreadsheets.Values.Get(spreadsheetId, range);
        request.ValueRenderOption = SpreadsheetsResource
            .ValuesResource
            .GetRequest
            .ValueRenderOptionEnum
            .UNFORMATTEDVALUE;
        return await request.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ClearValuesAsync(string spreadsheetId, string range, CancellationToken cancellationToken) =>
        await _service
            .Spreadsheets.Values.Clear(new ClearValuesRequest(), spreadsheetId, range)
            .ExecuteAsync(cancellationToken)
            .ConfigureAwait(false);

    public void Dispose()
    {
        if (_ownsService)
        {
            _service.Dispose();
        }
    }
}
