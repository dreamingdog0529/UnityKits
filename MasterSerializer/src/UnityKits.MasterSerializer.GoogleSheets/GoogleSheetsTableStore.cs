using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.GoogleSheets;

public sealed class GoogleSheetsTableStore : IMasterTableStore, IDisposable
{
    static readonly Action<ILogger, string, TemplateSyncAction, string, Exception?> _logTemplateSynced =
        LoggerMessage.Define<string, TemplateSyncAction, string>(
            LogLevel.Information,
            new EventId(1, "SheetsTemplateSynced"),
            "Google Sheets template '{TableName}': {Action} ({Location})."
        );

    readonly ISheetsService _sheets;
    readonly string _spreadsheetId;
    readonly GoogleSheetTemplateOptions _templateOptions;
    readonly ILogger<GoogleSheetsTableStore> _logger;
    readonly bool _ownsService;
    readonly IReadOnlyDictionary<string, MasterSchema>? _relatedSchemas;
    bool _disposed;

    internal GoogleSheetsTableStore(
        ISheetsService sheets,
        string spreadsheetId,
        GoogleSheetTemplateOptions? templateOptions = null,
        ILogger<GoogleSheetsTableStore>? logger = null,
        bool ownsService = false,
        IReadOnlyDictionary<string, MasterSchema>? relatedSchemas = null
    )
    {
        _sheets = sheets ?? throw new ArgumentNullException(nameof(sheets));
        if (string.IsNullOrWhiteSpace(spreadsheetId))
        {
            throw new ArgumentException("Spreadsheet id must not be empty.", nameof(spreadsheetId));
        }

        _spreadsheetId = spreadsheetId;
        _templateOptions = templateOptions ?? GoogleSheetTemplateOptions.Default;
        _logger = logger ?? NullLogger<GoogleSheetsTableStore>.Instance;
        _ownsService = ownsService;
        _relatedSchemas = relatedSchemas;
    }

    public string SpreadsheetId => _spreadsheetId;

    public GoogleSheetTemplateOptions TemplateOptions => _templateOptions;

    public static async Task<GoogleSheetsTableStore> CreateAsync(
        GoogleAuthOptions auth,
        string spreadsheetId,
        GoogleSheetTemplateOptions? templateOptions = null,
        ILogger<GoogleSheetsTableStore>? logger = null,
        IReadOnlyList<MasterSchema>? relatedSchemas = null,
        CancellationToken cancellationToken = default
    )
    {
        if (auth == null)
        {
            throw new ArgumentNullException(nameof(auth));
        }

        if (string.IsNullOrWhiteSpace(spreadsheetId))
        {
            throw new ArgumentException("Spreadsheet id must not be empty.", nameof(spreadsheetId));
        }

        var service = await new GoogleAuthenticator(auth)
            .CreateSheetsServiceAsync(cancellationToken)
            .ConfigureAwait(false);
        return new GoogleSheetsTableStore(
            new GoogleSheetsServiceAdapter(service, ownsService: true),
            spreadsheetId,
            templateOptions,
            logger,
            ownsService: true,
            relatedSchemas: BuildRelatedSchemasMap(relatedSchemas)
        );
    }

    internal static IReadOnlyDictionary<string, MasterSchema>? BuildRelatedSchemasMap(
        IReadOnlyList<MasterSchema>? relatedSchemas
    )
    {
        if (relatedSchemas == null || relatedSchemas.Count == 0)
        {
            return null;
        }

        var map = new Dictionary<string, MasterSchema>(relatedSchemas.Count, StringComparer.Ordinal);
        for (var i = 0; i < relatedSchemas.Count; i++)
        {
            var schema = relatedSchemas[i];
            if (schema != null)
            {
                map[schema.TableName] = schema;
            }
        }

        return map.Count > 0 ? map : null;
    }

    public async Task<TemplateSyncResult> SyncTemplateAsync(
        MasterSchema schema,
        TemplateSyncMode mode = TemplateSyncMode.SkipIfExists,
        CancellationToken cancellationToken = default
    )
    {
        ThrowIfDisposed();
        if (schema == null)
        {
            throw new ArgumentNullException(nameof(schema));
        }

        var exists = await SheetLifecycle
            .SheetExistsAsync(_sheets, _spreadsheetId, schema.TableName, cancellationToken)
            .ConfigureAwait(false);
        if (!exists)
        {
            var url = await SheetTemplateService
                .CreateSheetAsync(_sheets, _spreadsheetId, schema, _templateOptions, cancellationToken, _relatedSchemas)
                .ConfigureAwait(false);
            var created = new TemplateSyncResult(
                schema.TableName,
                TemplateSyncAction.Created,
                url,
                schema.Columns.Count
            );
            _logTemplateSynced(_logger, created.TableName, created.Action, created.Location, null);
            return created;
        }

        var defaultUrl = $"https://docs.google.com/spreadsheets/d/{_spreadsheetId}";
        switch (mode)
        {
            case TemplateSyncMode.CreateOnly:
                throw new InvalidOperationException($"Sheet '{schema.TableName}' already exists.");

            case TemplateSyncMode.SkipIfExists:
            {
                var skipped = new TemplateSyncResult(schema.TableName, TemplateSyncAction.Skipped, defaultUrl);
                _logTemplateSynced(_logger, skipped.TableName, skipped.Action, skipped.Location, null);
                return skipped;
            }

            case TemplateSyncMode.Rebuild:
                return await RebuildAsync(schema, cancellationToken).ConfigureAwait(false);

            case TemplateSyncMode.AppendMissing:
                return await AppendMissingColumnsAsync(schema, cancellationToken).ConfigureAwait(false);

            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown template sync mode.");
        }
    }

    public async Task<TableData> ReadTableAsync(MasterSchema schema, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (schema == null)
        {
            throw new ArgumentNullException(nameof(schema));
        }

        return await SheetDownloader
            .DownloadTableAsync(_sheets, _spreadsheetId, schema, cancellationToken)
            .ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsService)
        {
            _sheets.Dispose();
        }
    }

    async Task<TemplateSyncResult> RebuildAsync(MasterSchema schema, CancellationToken cancellationToken)
    {
        var existing = await SheetDownloader
            .DownloadTableAsync(_sheets, _spreadsheetId, schema, cancellationToken)
            .ConfigureAwait(false);
        var rebuiltRows = RemapRows(existing, schema);

        var tempTitle = $"__masterserializer_rebuild_{Guid.NewGuid():N}";
        var (url, newSheetId) = await SheetTemplateService
            .CreateSheetCoreAsync(
                _sheets,
                _spreadsheetId,
                schema,
                _templateOptions,
                cancellationToken,
                _relatedSchemas,
                sheetTitleOverride: tempTitle,
                minimumRowCount: 1 + rebuiltRows.Count
            )
            .ConfigureAwait(false);

        if (rebuiltRows.Count > 0)
        {
            try
            {
                await SheetTemplateService
                    .WriteRowsAsync(
                        _sheets,
                        _spreadsheetId,
                        schema,
                        rebuiltRows,
                        cancellationToken,
                        sheetTitleOverride: tempTitle
                    )
                    .ConfigureAwait(false);
            }
            catch
            {
                try
                {
                    await SheetLifecycle
                        .DeleteSheetAsync(_sheets, _spreadsheetId, tempTitle, CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch
                {
                    // Best-effort cleanup of the temporary sheet so the original sheet remains intact.
                }

                throw;
            }
        }

        await SheetLifecycle
            .DeleteSheetAsync(_sheets, _spreadsheetId, schema.TableName, cancellationToken)
            .ConfigureAwait(false);
        await SheetLifecycle
            .RenameSheetAsync(_sheets, _spreadsheetId, newSheetId, schema.TableName, cancellationToken)
            .ConfigureAwait(false);

        var result = new TemplateSyncResult(schema.TableName, TemplateSyncAction.Rebuilt, url);
        _logTemplateSynced(_logger, result.TableName, result.Action, result.Location, null);
        return result;
    }

    async Task<TemplateSyncResult> AppendMissingColumnsAsync(MasterSchema schema, CancellationToken cancellationToken)
    {
        var table = await SheetDownloader
            .DownloadTableAsync(_sheets, _spreadsheetId, schema, cancellationToken)
            .ConfigureAwait(false);
        var expectedHeaders = GetColumnNames(schema);
        var diff = SchemaHeaderDiff.Compare(table.Headers, expectedHeaders);
        var defaultUrl = $"https://docs.google.com/spreadsheets/d/{_spreadsheetId}";

        if (diff.Kind == HeaderDiffKind.ExactMatch)
        {
            var upToDate = new TemplateSyncResult(schema.TableName, TemplateSyncAction.UpToDate, defaultUrl);
            _logTemplateSynced(_logger, upToDate.TableName, upToDate.Action, upToDate.Location, null);
            return upToDate;
        }

        var trimmedActualCount = CountNonBlankHeaders(table.Headers);
        if (
            diff.Kind != HeaderDiffKind.MissingColumns
            || !IsPrefixMatch(table.Headers, trimmedActualCount, expectedHeaders)
        )
        {
            throw new InvalidOperationException(
                $"Cannot append missing columns for sheet '{schema.TableName}': {diff}. Use Rebuild or fix manually."
            );
        }

        var url = await SheetTemplateService
            .AppendColumnsAsync(
                _sheets,
                _spreadsheetId,
                schema,
                startColumnIndex: trimmedActualCount,
                _templateOptions,
                cancellationToken,
                _relatedSchemas
            )
            .ConfigureAwait(false);
        var appended = new TemplateSyncResult(
            schema.TableName,
            TemplateSyncAction.ColumnsAppended,
            url,
            diff.MissingColumns.Count
        );
        _logTemplateSynced(_logger, appended.TableName, appended.Action, appended.Location, null);
        return appended;
    }

    static List<TableRow> RemapRows(TableData existing, MasterSchema schema)
    {
        var indexByHeader = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < existing.Headers.Count; i++)
        {
            if (!indexByHeader.ContainsKey(existing.Headers[i]))
            {
                indexByHeader[existing.Headers[i]] = i;
            }
        }

        var result = new List<TableRow>(existing.Rows.Count);
        for (var r = 0; r < existing.Rows.Count; r++)
        {
            var row = existing.Rows[r];
            var cells = new CellValue[schema.Columns.Count];
            for (var c = 0; c < schema.Columns.Count; c++)
            {
                cells[c] = indexByHeader.TryGetValue(schema.Columns[c].Name, out var idx) ? row[idx] : default;
            }

            result.Add(new TableRow(row.RowNumber, cells));
        }

        return result;
    }

    static string[] GetColumnNames(MasterSchema schema)
    {
        var names = new string[schema.Columns.Count];
        for (var i = 0; i < schema.Columns.Count; i++)
        {
            names[i] = schema.Columns[i].Name;
        }

        return names;
    }

    static int CountNonBlankHeaders(IReadOnlyList<string> headers)
    {
        var count = headers.Count;
        while (count > 0 && string.IsNullOrWhiteSpace(headers[count - 1]))
        {
            count--;
        }

        return count;
    }

    static bool IsPrefixMatch(IReadOnlyList<string> actual, int actualCount, string[] expected)
    {
        if (actualCount >= expected.Length)
        {
            return false;
        }

        for (var i = 0; i < actualCount; i++)
        {
            if (!string.Equals(actual[i], expected[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(GoogleSheetsTableStore));
        }
    }
}
