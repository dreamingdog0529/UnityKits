using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.Csv;

public sealed class CsvTableStore : IMasterTableStore
{
    static readonly Action<ILogger, string, TemplateSyncAction, string, Exception?> _logTemplateSynced =
        LoggerMessage.Define<string, TemplateSyncAction, string>(
            LogLevel.Information,
            new EventId(1, "CsvTemplateSynced"),
            "CSV template '{TableName}': {Action} ({Path})."
        );

    readonly CsvStoreOptions _options;
    readonly ILogger<CsvTableStore> _logger;

    public CsvTableStore(CsvStoreOptions options, ILogger<CsvTableStore>? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? NullLogger<CsvTableStore>.Instance;
    }

    public CsvTableStore(string rootDirectory, ILogger<CsvTableStore>? logger = null)
        : this(new CsvStoreOptions(rootDirectory), logger) { }

    public string GetTablePath(string tableName)
    {
        if (string.IsNullOrWhiteSpace(tableName))
        {
            throw new ArgumentException("Table name must not be empty.", nameof(tableName));
        }

        if (
            tableName.IndexOf('/') >= 0
            || tableName.IndexOf('\\') >= 0
            || tableName.IndexOf("..", StringComparison.Ordinal) >= 0
            || tableName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
        )
        {
            throw new ArgumentException(
                $"Table name '{tableName}' contains invalid path or filename characters.",
                nameof(tableName)
            );
        }

        var combined = Path.Combine(_options.RootDirectory, tableName + ".csv");
        var fullRoot = Path.GetFullPath(_options.RootDirectory);
        if (
            !fullRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
            && !fullRoot.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal)
        )
        {
            fullRoot += Path.DirectorySeparatorChar;
        }

        var fullCombined = Path.GetFullPath(combined);
        var comparison =
            Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!fullCombined.StartsWith(fullRoot, comparison))
        {
            throw new ArgumentException(
                $"Table name '{tableName}' resolves outside the configured CSV root directory.",
                nameof(tableName)
            );
        }

        return combined;
    }

    public Task<TemplateSyncResult> SyncTemplateAsync(
        MasterSchema schema,
        TemplateSyncMode mode = TemplateSyncMode.SkipIfExists,
        CancellationToken cancellationToken = default
    )
    {
        if (schema == null)
        {
            throw new ArgumentNullException(nameof(schema));
        }

        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_options.RootDirectory);

        var path = GetTablePath(schema.TableName);
        var expectedHeaders = GetColumnNames(schema);

        if (!File.Exists(path))
        {
            CsvIO.WriteHeaderOnly(path, schema.TableName, expectedHeaders, _options.Encoding, _options.NewLine);
            var created = new TemplateSyncResult(
                schema.TableName,
                TemplateSyncAction.Created,
                path,
                expectedHeaders.Length
            );
            _logTemplateSynced(_logger, created.TableName, created.Action, created.Location, null);
            return Task.FromResult(created);
        }

        switch (mode)
        {
            case TemplateSyncMode.CreateOnly:
                throw new InvalidOperationException($"CSV '{path}' already exists.");

            case TemplateSyncMode.SkipIfExists:
            {
                var skipped = new TemplateSyncResult(schema.TableName, TemplateSyncAction.Skipped, path);
                _logTemplateSynced(_logger, skipped.TableName, skipped.Action, skipped.Location, null);
                return Task.FromResult(skipped);
            }

            case TemplateSyncMode.Rebuild:
            {
                var existing = CsvIO.ReadFile(path, schema.TableName, _options.Encoding);
                var rebuiltRows = RemapRows(existing, schema);
                var table = new TableData(schema.TableName, expectedHeaders, rebuiltRows);
                CsvIO.WriteTable(path, table, _options.Encoding, _options.NewLine);
                var rebuilt = new TemplateSyncResult(schema.TableName, TemplateSyncAction.Rebuilt, path);
                _logTemplateSynced(_logger, rebuilt.TableName, rebuilt.Action, rebuilt.Location, null);
                return Task.FromResult(rebuilt);
            }

            case TemplateSyncMode.AppendMissing:
            {
                var existing = CsvIO.ReadFile(path, schema.TableName, _options.Encoding);
                var diff = SchemaHeaderDiff.Compare(existing.Headers, expectedHeaders);
                if (diff.Kind == HeaderDiffKind.ExactMatch)
                {
                    var upToDate = new TemplateSyncResult(schema.TableName, TemplateSyncAction.UpToDate, path);
                    _logTemplateSynced(_logger, upToDate.TableName, upToDate.Action, upToDate.Location, null);
                    return Task.FromResult(upToDate);
                }

                if (diff.Kind != HeaderDiffKind.MissingColumns || !IsPrefixMatch(existing.Headers, expectedHeaders))
                {
                    throw new InvalidOperationException(
                        $"Cannot append missing columns for '{path}': {diff}. Use Rebuild or fix the file manually."
                    );
                }

                var rows = new List<TableRow>(existing.Rows.Count);
                for (var r = 0; r < existing.Rows.Count; r++)
                {
                    var existingRow = existing.Rows[r];
                    var cells = new CellValue[expectedHeaders.Length];
                    for (var c = 0; c < expectedHeaders.Length; c++)
                    {
                        cells[c] = c < existingRow.Cells.Count ? existingRow.Cells[c] : default;
                    }

                    rows.Add(new TableRow(existingRow.RowNumber, cells));
                }

                CsvIO.WriteTable(
                    path,
                    new TableData(schema.TableName, expectedHeaders, rows),
                    _options.Encoding,
                    _options.NewLine
                );
                var appended = new TemplateSyncResult(
                    schema.TableName,
                    TemplateSyncAction.ColumnsAppended,
                    path,
                    diff.MissingColumns.Count
                );
                _logTemplateSynced(_logger, appended.TableName, appended.Action, appended.Location, null);
                return Task.FromResult(appended);
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown template sync mode.");
        }
    }

    public Task<TableData> ReadTableAsync(MasterSchema schema, CancellationToken cancellationToken = default)
    {
        if (schema == null)
        {
            throw new ArgumentNullException(nameof(schema));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var path = GetTablePath(schema.TableName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Master CSV not found for table '{schema.TableName}'.", path);
        }

        return Task.FromResult(CsvIO.ReadFile(path, schema.TableName, _options.Encoding));
    }

    public Task WriteTableAsync(TableData table, CancellationToken cancellationToken = default)
    {
        if (table == null)
        {
            throw new ArgumentNullException(nameof(table));
        }

        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_options.RootDirectory);
        var path = GetTablePath(table.TableName);
        CsvIO.WriteTable(path, table, _options.Encoding, _options.NewLine);
        return Task.CompletedTask;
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

    static bool IsPrefixMatch(IReadOnlyList<string> actual, string[] expected)
    {
        var actualCount = actual.Count;
        while (actualCount > 0 && string.IsNullOrWhiteSpace(actual[actualCount - 1]))
        {
            actualCount--;
        }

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
}
