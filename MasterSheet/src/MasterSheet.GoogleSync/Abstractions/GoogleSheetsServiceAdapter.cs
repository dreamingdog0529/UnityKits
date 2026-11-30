using System;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Sheets.v4;
using Google.Apis.Sheets.v4.Data;

namespace MasterSheet.GoogleSync;

public sealed class GoogleSheetsServiceAdapter : ISheetsService
{
    readonly SheetsService service;

    public GoogleSheetsServiceAdapter(SheetsService service)
    {
        this.service = service ?? throw new ArgumentNullException(nameof(service));
    }

    public SheetsService Underlying => service;

    public async Task<Spreadsheet> GetSpreadsheetAsync(
        string spreadsheetId,
        CancellationToken cancellationToken
    ) =>
        await service
            .Spreadsheets.Get(spreadsheetId)
            .ExecuteAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<BatchUpdateSpreadsheetResponse> BatchUpdateAsync(
        string spreadsheetId,
        BatchUpdateSpreadsheetRequest request,
        CancellationToken cancellationToken
    ) =>
        await service
            .Spreadsheets.BatchUpdate(request, spreadsheetId)
            .ExecuteAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<ValueRange> GetValuesAsync(
        string spreadsheetId,
        string range,
        CancellationToken cancellationToken
    )
    {
        var request = service.Spreadsheets.Values.Get(spreadsheetId, range);
        request.ValueRenderOption = SpreadsheetsResource
            .ValuesResource
            .GetRequest
            .ValueRenderOptionEnum
            .UNFORMATTEDVALUE;
        return await request.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ClearValuesAsync(
        string spreadsheetId,
        string range,
        CancellationToken cancellationToken
    ) =>
        await service
            .Spreadsheets.Values.Clear(new ClearValuesRequest(), spreadsheetId, range)
            .ExecuteAsync(cancellationToken)
            .ConfigureAwait(false);
}
