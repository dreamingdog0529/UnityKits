using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.MasterSheet.Core;

namespace UnityKits.MasterSheet.Csv;

public sealed class CsvMasterSheetStore : IMasterSheetStore
{
    readonly string _rootDirectory;

    public CsvMasterSheetStore(string rootDirectory)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
        {
            throw new ArgumentException("Root directory must not be empty.", nameof(rootDirectory));
        }

        this._rootDirectory = rootDirectory;
    }

    public string GetPath(MasterSchema schema) => Path.Combine(_rootDirectory, schema.TableName + ".csv");

    public Task<string> PrepareTemplateAsync(MasterSchema schema, PrepareTemplateOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        options ??= PrepareTemplateOptions.Default;
        Directory.CreateDirectory(_rootDirectory);

        var path = GetPath(schema);
        var exists = File.Exists(path);

        if (!exists)
        {
            CsvIO.WriteHeaderOnly(path, schema.ColumnNames);
            return Task.FromResult($"Created CSV template '{path}'.");
        }

        switch (options.Mode)
        {
            case PrepareTemplateMode.CreateOnly:
                throw new InvalidOperationException($"CSV '{path}' already exists.");

            case PrepareTemplateMode.SkipIfExists:
                return Task.FromResult($"CSV '{path}' already exists; skipped.");

            case PrepareTemplateMode.Rebuild:
            {
                var existing = CsvIO.ReadFile(path, schema.TableName);
                var rebuiltRows = RemapRows(existing, schema);
                var table = new SheetTable(schema.TableName, schema.ColumnNames.ToList(), rebuiltRows);
                CsvIO.WriteTable(path, table);
                return Task.FromResult($"Rebuilt CSV template '{path}' (rows={rebuiltRows.Count}).");
            }

            case PrepareTemplateMode.AppendMissingColumns:
            {
                var existing = CsvIO.ReadFile(path, schema.TableName);
                var diff = SchemaHeaderDiff.Compare(existing.Headers, schema.ColumnNames);
                if (diff.Kind == HeaderDiffKind.Match)
                {
                    return Task.FromResult($"CSV '{path}' headers already match.");
                }

                if (diff.Kind != HeaderDiffKind.MissingTrailingColumns)
                {
                    throw new InvalidOperationException($"Cannot AppendMissingColumns for '{path}': {diff}. Use Rebuild or fix the file manually.");
                }

                var newHeaders = schema.ColumnNames.ToList();
                var rows = existing
                    .Rows.Select(row =>
                    {
                        var cells = new List<CellValue>(newHeaders.Count);
                        for (var i = 0; i < newHeaders.Count; i++)
                        {
                            cells.Add(i < row.Cells.Count ? row.Cells[i] : default);
                        }

                        return new SheetRow(row.SheetRowNumber, cells);
                    })
                    .ToList();

                CsvIO.WriteTable(path, new SheetTable(schema.TableName, newHeaders, rows));
                return Task.FromResult($"Appended columns [{string.Join(", ", diff.MissingTrailingColumns)}] to '{path}'.");
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(options), options.Mode, "Unknown ensure mode.");
        }
    }

    public Task<SheetTable> DownloadAsync(MasterSchema schema, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = GetPath(schema);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Master CSV not found for table '{schema.TableName}'.", path);
        }

        return Task.FromResult(CsvIO.ReadFile(path, schema.TableName));
    }

    static List<SheetRow> RemapRows(SheetTable existing, MasterSchema schema)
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
                if (indexByHeader.TryGetValue(column.Name, out var idx) || indexByHeader.TryGetValue(column.Name, out idx))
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
}
