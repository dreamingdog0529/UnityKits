using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MasterSheet.Core;
using MasterSheet.GoogleDrive;

namespace MasterSheet.GoogleSync;

public sealed class GoogleSheetsStore : IMasterSheetStore
{
    readonly Func<CancellationToken, Task<ISheetsService>> _sheetsFactory;
    readonly string _spreadsheetId;
    readonly SheetTemplateOptions _templateOptions;

    public GoogleSheetsStore(
        GoogleAuthOptions authOptions,
        string spreadsheetId,
        SheetTemplateOptions? templateOptions = null
    )
    {
        if (authOptions == null)
        {
            throw new ArgumentNullException(nameof(authOptions));
        }

        if (string.IsNullOrWhiteSpace(spreadsheetId))
        {
            throw new ArgumentException("Spreadsheet id must not be empty.", nameof(spreadsheetId));
        }

        this._spreadsheetId = spreadsheetId;
        this._templateOptions = templateOptions ?? SheetTemplateOptions.Default;
        _sheetsFactory = async ct =>
        {
            var service = await GoogleSheetsAuth
                .GetOrCreateSharedAsync(authOptions, ct)
                .ConfigureAwait(false);
            return new GoogleSheetsServiceAdapter(service);
        };
    }

    public GoogleSheetsStore(
        ISheetsService sheets,
        string spreadsheetId,
        SheetTemplateOptions? templateOptions = null
    )
    {
        if (sheets == null)
        {
            throw new ArgumentNullException(nameof(sheets));
        }

        if (string.IsNullOrWhiteSpace(spreadsheetId))
        {
            throw new ArgumentException("Spreadsheet id must not be empty.", nameof(spreadsheetId));
        }

        this._spreadsheetId = spreadsheetId;
        this._templateOptions = templateOptions ?? SheetTemplateOptions.Default;
        _sheetsFactory = _ => Task.FromResult(sheets);
    }

    public string SpreadsheetId => _spreadsheetId;

    public SheetTemplateOptions TemplateOptions => _templateOptions;

    public async Task<string> EnsureTemplateAsync(
        MasterSchema schema,
        EnsureTemplateOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        options ??= EnsureTemplateOptions.Default;
        var sheets = await _sheetsFactory(cancellationToken).ConfigureAwait(false);
        var exists = await SheetLifecycle
            .SheetExistsAsync(sheets, _spreadsheetId, schema.TableName, cancellationToken)
            .ConfigureAwait(false);

        if (!exists)
        {
            return await SheetTemplateService
                .CreateSheetAsync(
                    sheets,
                    _spreadsheetId,
                    schema,
                    _templateOptions,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        switch (options.Mode)
        {
            case EnsureTemplateMode.CreateOnly:
                throw new InvalidOperationException($"Sheet '{schema.TableName}' already exists.");

            case EnsureTemplateMode.SkipIfExists:
                return $"Sheet '{schema.TableName}' already exists; skipped.";

            case EnsureTemplateMode.RebuildTemplate:
                return await RebuildTemplateAsync(sheets, schema, cancellationToken)
                    .ConfigureAwait(false);

            case EnsureTemplateMode.EnsureHeaders:
                return await EnsureHeadersAsync(sheets, schema, cancellationToken)
                    .ConfigureAwait(false);

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    options.Mode,
                    "Unknown ensure mode."
                );
        }
    }

    public async Task<SheetTable> DownloadAsync(
        MasterSchema schema,
        CancellationToken cancellationToken = default
    )
    {
        var sheets = await _sheetsFactory(cancellationToken).ConfigureAwait(false);
        return await SheetDownloader
            .DownloadTableAsync(sheets, _spreadsheetId, schema, cancellationToken)
            .ConfigureAwait(false);
    }

    async Task<string> RebuildTemplateAsync(
        ISheetsService sheets,
        MasterSchema schema,
        CancellationToken cancellationToken
    )
    {
        var existing = await DownloadExistingTableAsync(sheets, schema, cancellationToken)
            .ConfigureAwait(false);
        var rebuiltRows = RemapRows(existing, schema);

        await SheetLifecycle
            .DeleteSheetAsync(sheets, _spreadsheetId, schema.TableName, cancellationToken)
            .ConfigureAwait(false);
        var message = await SheetTemplateService
            .CreateSheetAsync(sheets, _spreadsheetId, schema, _templateOptions, cancellationToken)
            .ConfigureAwait(false);

        if (rebuiltRows.Count > 0)
        {
            await SheetTemplateService
                .WriteRowsAsync(sheets, _spreadsheetId, schema, rebuiltRows, cancellationToken)
                .ConfigureAwait(false);
        }

        return $"{message} Preserved {rebuiltRows.Count} existing row(s).";
    }

    async Task<SheetTable> DownloadExistingTableAsync(
        ISheetsService sheets,
        MasterSchema schema,
        CancellationToken cancellationToken
    )
    {
        // 再構築前のシートは新しいスキーマより列が多いことがあるため、範囲を絞らずシート全体を読みます。
        var response = await sheets
            .GetValuesAsync(_spreadsheetId, $"'{schema.TableName}'", cancellationToken)
            .ConfigureAwait(false);
        var raw = response.Values ?? new List<IList<object>>();
        return SheetTable.FromRawRows(schema.TableName, ConvertSerialDates(raw, schema));
    }

    static IReadOnlyList<SheetRow> RemapRows(SheetTable existing, MasterSchema schema)
    {
        var indexByHeader = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < existing.Headers.Count; i++)
        {
            if (!indexByHeader.ContainsKey(existing.Headers[i]))
            {
                indexByHeader[existing.Headers[i]] = i;
            }
        }

        var result = new List<SheetRow>(existing.Rows.Count);
        foreach (var row in existing.Rows)
        {
            var cells = new List<CellValue>(schema.Columns.Count);
            foreach (var column in schema.Columns)
            {
                // 今のヘッダーラベルを優先します。なければ、0.6 より前のテンプレート向けに C# の名前を使います。
                if (
                    indexByHeader.TryGetValue(column.HeaderLabel, out var idx)
                    || indexByHeader.TryGetValue(column.Name, out idx)
                )
                {
                    cells.Add(row[idx]);
                }
                else
                {
                    cells.Add(default);
                }
            }

            result.Add(new SheetRow(row.SheetRowNumber, cells));
        }

        return result;
    }

    // 書式なし値では日付セルがシリアル値 (数値) で届くため、新スキーマで DateTime になる列だけ日付へ戻します。
    static List<IList<object>> ConvertSerialDates(IList<IList<object>> raw, MasterSchema schema)
    {
        if (raw.Count == 0)
        {
            return new List<IList<object>>();
        }

        var indexByHeader = new Dictionary<string, int>(StringComparer.Ordinal);
        var headerRow = raw[0];
        for (var i = 0; i < headerRow.Count; i++)
        {
            var header = headerRow[i]?.ToString() ?? string.Empty;
            if (!indexByHeader.ContainsKey(header))
            {
                indexByHeader[header] = i;
            }
        }

        var dateColumns = new HashSet<int>();
        foreach (var column in schema.Columns)
        {
            if ((Nullable.GetUnderlyingType(column.ClrType) ?? column.ClrType) != typeof(DateTime))
            {
                continue;
            }

            if (
                indexByHeader.TryGetValue(column.HeaderLabel, out var idx)
                || indexByHeader.TryGetValue(column.Name, out idx)
            )
            {
                dateColumns.Add(idx);
            }
        }

        if (dateColumns.Count == 0)
        {
            return new List<IList<object>>(raw);
        }

        var result = new List<IList<object>>(raw.Count) { headerRow };
        for (var r = 1; r < raw.Count; r++)
        {
            var row = raw[r];
            var converted = new List<object>(row.Count);
            for (var c = 0; c < row.Count; c++)
            {
                var cell = row[c];
                if (dateColumns.Contains(c) && cell is double or float or int or long or decimal)
                {
                    cell = DateTime.FromOADate(
                        Convert.ToDouble(cell, System.Globalization.CultureInfo.InvariantCulture)
                    );
                }

                converted.Add(cell);
            }

            result.Add(converted);
        }

        return result;
    }

    async Task<string> EnsureHeadersAsync(
        ISheetsService sheets,
        MasterSchema schema,
        CancellationToken cancellationToken
    )
    {
        var table = await SheetDownloader
            .DownloadTableAsync(sheets, _spreadsheetId, schema, cancellationToken)
            .ConfigureAwait(false);
        var diff = SchemaHeaderDiff.Compare(table.Headers, schema.HeaderLabels);
        if (diff.Kind == HeaderDiffKind.Match)
        {
            return $"Sheet '{schema.TableName}' headers already match.";
        }

        if (diff.Kind != HeaderDiffKind.MissingTrailingColumns)
        {
            throw new InvalidOperationException(
                $"Cannot EnsureHeaders for sheet '{schema.TableName}': {diff}. Use RebuildTemplate or fix manually."
            );
        }

        return await SheetTemplateService
            .AppendColumnsAsync(
                sheets,
                _spreadsheetId,
                schema,
                startColumnIndex: diff.ActualHeaders.Count,
                _templateOptions,
                cancellationToken
            )
            .ConfigureAwait(false);
    }
}
