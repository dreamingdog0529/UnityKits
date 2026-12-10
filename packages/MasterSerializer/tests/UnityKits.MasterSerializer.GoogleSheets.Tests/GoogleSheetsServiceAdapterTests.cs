using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Json;
using Google.Apis.Sheets.v4.Data;
using NUnit.Framework;
using UnityKits.MasterSerializer.GoogleSheets.Tests.StandIns;
using UnityKits.MasterSerializer.GoogleSheets.Tests.Tables;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.GoogleSheets.Tests;

public sealed class GoogleSheetsServiceAdapterTests
{
    private static readonly string[] _expectedSampleHeaders = { "Id", "Name", "Type", "Cost" };

    [Test]
    public void Constructor_NullService_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => _ = new GoogleSheetsServiceAdapter(null!));
    }

    [Test]
    public async Task GetSpreadsheetAsync_SendsPathAndFieldsQuery_AndDeserializesSpreadsheet()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson(
            new Spreadsheet
            {
                SpreadsheetId = "ss-123",
                Sheets = new List<Sheet>
                {
                    new()
                    {
                        Properties = new SheetProperties
                        {
                            SheetId = 42,
                            Title = "SampleMaster",
                            GridProperties = new GridProperties { RowCount = 100, ColumnCount = 4 },
                        },
                    },
                },
            }
        );

        using var sheetsService = standIn.CreateSheetsService();
        using var adapter = new GoogleSheetsServiceAdapter(sheetsService);

        var spreadsheet = await adapter.GetSpreadsheetAsync("ss-123", CancellationToken.None);

        Assert.That(standIn.Requests, Has.Count.EqualTo(1));
        var req = standIn.Requests[0];
        Assert.That(req.Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(req.Path, Is.EqualTo("/v4/spreadsheets/ss-123"));
        Assert.That(
            req.UnescapedQuery,
            Does.Contain("fields=spreadsheetId,sheets(properties(sheetId,title,gridProperties))")
        );

        Assert.That(spreadsheet.SpreadsheetId, Is.EqualTo("ss-123"));
        Assert.That(spreadsheet.Sheets, Has.Count.EqualTo(1));
        Assert.That(spreadsheet.Sheets[0].Properties.SheetId, Is.EqualTo(42));
        Assert.That(spreadsheet.Sheets[0].Properties.Title, Is.EqualTo("SampleMaster"));
        Assert.That(spreadsheet.Sheets[0].Properties.GridProperties.RowCount, Is.EqualTo(100));
        Assert.That(spreadsheet.Sheets[0].Properties.GridProperties.ColumnCount, Is.EqualTo(4));
    }

    [Test]
    public async Task BatchUpdateAsync_PostsJsonToBatchUpdatePath_AndDeserializesResponse()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson(
            new BatchUpdateSpreadsheetResponse
            {
                SpreadsheetId = "ss-123",
                Replies = new List<Response>
                {
                    new()
                    {
                        AddSheet = new AddSheetResponse
                        {
                            Properties = new SheetProperties { SheetId = 7, Title = "NewSheet" },
                        },
                    },
                },
            }
        );

        using var sheetsService = standIn.CreateSheetsService();
        using var adapter = new GoogleSheetsServiceAdapter(sheetsService);

        var request = new BatchUpdateSpreadsheetRequest
        {
            Requests = new List<Request>
            {
                new() { AddSheet = new AddSheetRequest { Properties = new SheetProperties { Title = "NewSheet" } } },
            },
        };

        var response = await adapter.BatchUpdateAsync("ss-123", request, CancellationToken.None);

        Assert.That(standIn.Requests, Has.Count.EqualTo(1));
        var req = standIn.Requests[0];
        Assert.That(req.Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(req.Path, Is.EqualTo("/v4/spreadsheets/ss-123:batchUpdate"));
        Assert.That(req.Body, Is.Not.Null);
        using (var doc = JsonDocument.Parse(req.Body!))
        {
            var title = doc
                .RootElement.GetProperty("requests")[0]
                .GetProperty("addSheet")
                .GetProperty("properties")
                .GetProperty("title")
                .GetString();
            Assert.That(title, Is.EqualTo("NewSheet"));
        }

        Assert.That(response.SpreadsheetId, Is.EqualTo("ss-123"));
        Assert.That(response.Replies, Has.Count.EqualTo(1));
        Assert.That(response.Replies[0].AddSheet.Properties.SheetId, Is.EqualTo(7));
        Assert.That(response.Replies[0].AddSheet.Properties.Title, Is.EqualTo("NewSheet"));
    }

    [Test]
    public async Task GetValuesAsync_SendsUnformattedValueRenderOption_AndDeserializesValueRange()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson(
            new ValueRange
            {
                Range = "'SampleMaster'!A1:D2",
                Values = new List<IList<object>>
                {
                    new List<object> { "Id", "Name", "Type", "Cost" },
                    new List<object> { 1, "Slime", "Unit", 10 },
                },
            }
        );

        using var sheetsService = standIn.CreateSheetsService();
        using var adapter = new GoogleSheetsServiceAdapter(sheetsService);

        var valueRange = await adapter.GetValuesAsync("ss-123", "'SampleMaster'", CancellationToken.None);

        Assert.That(standIn.Requests, Has.Count.EqualTo(1));
        var req = standIn.Requests[0];
        Assert.That(req.Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(req.Path, Does.StartWith("/v4/spreadsheets/ss-123/values/"));
        Assert.That(req.UnescapedQuery, Does.Contain("valueRenderOption=UNFORMATTED_VALUE"));

        Assert.That(valueRange.Values, Has.Count.EqualTo(2));
        Assert.That(valueRange.Values[0].Select(v => v.ToString()), Is.EqualTo(_expectedSampleHeaders));
        Assert.That(valueRange.Values[1][1].ToString(), Is.EqualTo("Slime"));
    }

    [Test]
    public async Task ClearValuesAsync_PostsToClearPath()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson("""{"spreadsheetId":"ss-123","clearedRange":"'SampleMaster'!A1:D10"}""");

        using var sheetsService = standIn.CreateSheetsService();
        using var adapter = new GoogleSheetsServiceAdapter(sheetsService);

        await adapter.ClearValuesAsync("ss-123", "'SampleMaster'", CancellationToken.None);

        Assert.That(standIn.Requests, Has.Count.EqualTo(1));
        var req = standIn.Requests[0];
        Assert.That(req.Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(req.Path, Does.StartWith("/v4/spreadsheets/ss-123/values/"));
        Assert.That(req.Path, Does.EndWith(":clear"));
    }

    [Test]
    public void Dispose_OwnsServiceTrue_DisposesUnderlyingSheetsService()
    {
        using var standIn = new GoogleApiHttpStandIn();
        var sheetsService = standIn.CreateSheetsService();
        var adapter = new GoogleSheetsServiceAdapter(sheetsService, ownsService: true);

        adapter.Dispose();

        Assert.That(standIn.DisposedHandlerCount, Is.EqualTo(1));
        Assert.ThrowsAsync<ObjectDisposedException>(() =>
            sheetsService.Spreadsheets.Get("ss-123").ExecuteAsync(CancellationToken.None)
        );
    }

    [Test]
    public async Task Dispose_OwnsServiceFalse_DoesNotDisposeUnderlyingSheetsService()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson(new Spreadsheet { SpreadsheetId = "ss-123" });

        using var sheetsService = standIn.CreateSheetsService();
        var adapter = new GoogleSheetsServiceAdapter(sheetsService, ownsService: false);

        adapter.Dispose();

        Assert.That(standIn.DisposedHandlerCount, Is.EqualTo(0));
        var result = await sheetsService.Spreadsheets.Get("ss-123").ExecuteAsync(CancellationToken.None);
        Assert.That(result.SpreadsheetId, Is.EqualTo("ss-123"));
    }

    [Test]
    public void HttpErrorAndCancellation_PropagateGoogleApiExceptionAndOperationCanceledException()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueGoogleApiError(HttpStatusCode.NotFound, "Spreadsheet not found.", "notFound");

        using var sheetsService = standIn.CreateSheetsService();
        using var adapter = new GoogleSheetsServiceAdapter(sheetsService);

        var ex = Assert.ThrowsAsync<Google.GoogleApiException>(() =>
            adapter.GetSpreadsheetAsync("missing-ss", CancellationToken.None)
        );
        Assert.That(ex?.HttpStatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.CatchAsync<OperationCanceledException>(() => adapter.GetValuesAsync("ss-123", "Card!A1:B2", cts.Token));
        Assert.That(standIn.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task GoogleSheetsTableStore_EndToEndUploadAndDownload_WorksThroughHttpStandIn()
    {
        const string spreadsheetId = "ss-e2e";
        var inMemoryBackend = new InMemorySheetsHttpBackend(spreadsheetId);
        using var standIn = new GoogleApiHttpStandIn(inMemoryBackend.Handle);
        using var sheetsService = standIn.CreateSheetsService();
        using var adapter = new GoogleSheetsServiceAdapter(sheetsService, ownsService: false);
        using var store = new GoogleSheetsTableStore(adapter, spreadsheetId);

        // 1. Upload template via HTTP batchUpdate
        var created = await store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.CreateOnly);
        Assert.That(created.Action, Is.EqualTo(TemplateSyncAction.Created));
        Assert.That(created.AddedColumnCount, Is.EqualTo(4));

        // 2. Write data rows via SheetTemplateService (HTTP batchUpdate)
        var rowsToUpload = TableData.FromRawRows(
            SampleMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Type", "Cost" },
                new List<object> { "1", "Slime", "Unit", "10" },
                new List<object> { "2", "Fireball", "Magic", "25" },
            }
        );
        await SheetTemplateService.WriteRowsAsync(
            adapter,
            spreadsheetId,
            SampleMasterTable.Schema,
            rowsToUpload.Rows,
            CancellationToken.None
        );

        // 3. Download table via HTTP values.get
        var downloaded = await store.ReadTableAsync(SampleMasterTable.Schema);
        Assert.That(downloaded.Headers, Is.EqualTo(_expectedSampleHeaders));
        Assert.That(downloaded.Rows, Has.Count.EqualTo(2));
        Assert.That(downloaded.Rows[0][0].RawText, Is.EqualTo("1"));
        Assert.That(downloaded.Rows[0][1].RawText, Is.EqualTo("Slime"));
        Assert.That(downloaded.Rows[1][1].RawText, Is.EqualTo("Fireball"));
        Assert.That(downloaded.Rows[1][3].RawText, Is.EqualTo("25"));

        // 4. Rebuild over HTTP and verify data preserved
        var rebuilt = await store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.Rebuild);
        Assert.That(rebuilt.Action, Is.EqualTo(TemplateSyncAction.Rebuilt));

        var afterRebuild = await store.ReadTableAsync(SampleMasterTable.Schema);
        Assert.That(afterRebuild.Headers, Is.EqualTo(_expectedSampleHeaders));
        Assert.That(afterRebuild.Rows, Has.Count.EqualTo(2));
        Assert.That(afterRebuild.Rows[0][1].RawText, Is.EqualTo("Slime"));
        Assert.That(afterRebuild.Rows[1][1].RawText, Is.EqualTo("Fireball"));

        Assert.That(standIn.Requests.Any(r => r.Path.EndsWith(":batchUpdate", StringComparison.Ordinal)), Is.True);
        Assert.That(
            standIn.Requests.Any(r =>
                r.Method == HttpMethod.Get && r.Path.Contains("/values/", StringComparison.Ordinal)
            ),
            Is.True
        );
    }

    private sealed class InMemorySheetsHttpBackend
    {
        private readonly string _spreadsheetId;
        private readonly List<Sheet> _sheets = new();
        private readonly Dictionary<string, List<IList<object>>> _valuesByTitle = new(StringComparer.Ordinal);
        private int _nextSheetId = 1;

        public InMemorySheetsHttpBackend(string spreadsheetId)
        {
            _spreadsheetId = spreadsheetId;
        }

        public HttpResponseMessage Handle(RecordedHttpRequest req)
        {
            var basePath = $"/v4/spreadsheets/{_spreadsheetId}";
            if (req.Method == HttpMethod.Get && string.Equals(req.Path, basePath, StringComparison.Ordinal))
            {
                return GoogleApiHttpStandIn.JsonResponse(
                    new Spreadsheet { SpreadsheetId = _spreadsheetId, Sheets = new List<Sheet>(_sheets) }
                );
            }

            if (
                req.Method == HttpMethod.Post
                && string.Equals(req.Path, $"{basePath}:batchUpdate", StringComparison.Ordinal)
            )
            {
                var batch = NewtonsoftJsonSerializer.Instance.Deserialize<BatchUpdateSpreadsheetRequest>(
                    req.Body ?? "{}"
                );
                return GoogleApiHttpStandIn.JsonResponse(ApplyBatchUpdate(batch));
            }

            var valuesPrefix = $"{basePath}/values/";
            if (req.Path.StartsWith(valuesPrefix, StringComparison.Ordinal))
            {
                var remainder = Uri.UnescapeDataString(req.Path.AsSpan(valuesPrefix.Length));
                if (req.Method == HttpMethod.Post && remainder.EndsWith(":clear", StringComparison.Ordinal))
                {
                    var range = remainder.Substring(0, remainder.Length - ":clear".Length);
                    _valuesByTitle.Remove(ExtractSheetTitle(range));
                    return GoogleApiHttpStandIn.JsonResponse(
                        new ClearValuesResponse { SpreadsheetId = _spreadsheetId, ClearedRange = range }
                    );
                }

                if (req.Method == HttpMethod.Get)
                {
                    var title = ExtractSheetTitle(remainder);
                    var rows = _valuesByTitle.TryGetValue(title, out var found) ? found : new List<IList<object>>();
                    return GoogleApiHttpStandIn.JsonResponse(new ValueRange { Range = remainder, Values = rows });
                }
            }

            return GoogleApiHttpStandIn.GoogleApiErrorResponse(
                HttpStatusCode.NotFound,
                $"Unexpected Sheets API request: {req.Method} {req.Path}",
                "notFound"
            );
        }

        private BatchUpdateSpreadsheetResponse ApplyBatchUpdate(BatchUpdateSpreadsheetRequest batch)
        {
            var replies = new List<Response>();
            foreach (var request in batch.Requests ?? Enumerable.Empty<Request>())
            {
                if (request.AddSheet is not null)
                {
                    var props = new SheetProperties
                    {
                        SheetId = _nextSheetId++,
                        Title = request.AddSheet.Properties.Title,
                        GridProperties = request.AddSheet.Properties.GridProperties,
                    };
                    _sheets.Add(new Sheet { Properties = props });
                    replies.Add(new Response { AddSheet = new AddSheetResponse { Properties = props } });
                }
                else if (request.DeleteSheet is not null)
                {
                    var removed = _sheets.FirstOrDefault(s => s.Properties.SheetId == request.DeleteSheet.SheetId);
                    if (removed is not null)
                    {
                        _valuesByTitle.Remove(removed.Properties.Title);
                        _sheets.Remove(removed);
                    }

                    replies.Add(new Response());
                }
                else if (request.UpdateSheetProperties is not null)
                {
                    var target = _sheets.FirstOrDefault(s =>
                        s.Properties.SheetId == request.UpdateSheetProperties.Properties.SheetId
                    );
                    if (target is not null && !string.IsNullOrEmpty(request.UpdateSheetProperties.Properties.Title))
                    {
                        var oldTitle = target.Properties.Title;
                        var newTitle = request.UpdateSheetProperties.Properties.Title;
                        if (!string.Equals(oldTitle, newTitle, StringComparison.Ordinal))
                        {
                            if (_valuesByTitle.TryGetValue(oldTitle, out var existing))
                            {
                                _valuesByTitle.Remove(oldTitle);
                                _valuesByTitle[newTitle] = existing;
                            }

                            target.Properties.Title = newTitle;
                        }
                    }

                    replies.Add(new Response());
                }
                else if (request.UpdateCells is { Rows: not null })
                {
                    var target = _sheets.FirstOrDefault(s =>
                        s.Properties.SheetId == request.UpdateCells.Range?.SheetId
                    );
                    if (target is not null)
                    {
                        ApplyUpdateCells(target.Properties.Title, request.UpdateCells);
                    }

                    replies.Add(new Response());
                }
                else
                {
                    replies.Add(new Response());
                }
            }

            return new BatchUpdateSpreadsheetResponse { SpreadsheetId = _spreadsheetId, Replies = replies };
        }

        private void ApplyUpdateCells(string title, UpdateCellsRequest update)
        {
            if (!_valuesByTitle.TryGetValue(title, out var grid))
            {
                grid = new List<IList<object>>();
                _valuesByTitle[title] = grid;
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

                    var extended = rowValues[c].UserEnteredValue;
                    object cellValue = extended?.StringValue
                        ?? (object?)extended?.NumberValue
                        ?? (object?)extended?.BoolValue
                        ?? string.Empty;
                    targetRow[targetColIdx] = cellValue;
                }
            }
        }

        private static string ExtractSheetTitle(string range)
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
}
