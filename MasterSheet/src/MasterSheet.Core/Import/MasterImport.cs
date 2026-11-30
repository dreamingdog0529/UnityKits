using System;
using System.Collections.Generic;
using System.Linq;

namespace MasterSheet.Core;

public delegate bool TryParseSheetRow<T>(SheetRow row, out T? record, out ValidationReport report);

public static class MasterImport
{
    public static IReadOnlyList<T> ParseAll<T>(
        MasterSchema schema,
        SheetTable table,
        bool validateHeaders = true
    )
    {
        var result = TryParseAll<T>(schema, table, validateHeaders);
        result.Report.ThrowIfInvalid();
        return result.Records;
    }

    public static IReadOnlyList<T> ParseAll<T>(
        MasterSchema schema,
        SheetTable table,
        TryParseSheetRow<T> tryParseRow,
        bool validateHeaders = true
    )
    {
        var result = TryParseAll(schema, table, tryParseRow, validateHeaders);
        result.Report.ThrowIfInvalid();
        return result.Records;
    }

    public static MasterImportResult<T> TryParseAll<T>(
        MasterSchema schema,
        SheetTable table,
        bool validateHeaders = true
    ) =>
        TryParseAll<T>(
            schema,
            table,
            (SheetRow row, out T? record, out ValidationReport report) =>
                MasterRowParser.TryParseRow(schema, row, out record, out report),
            validateHeaders
        );

    public static MasterImportResult<T> TryParseAll<T>(
        MasterSchema schema,
        SheetTable table,
        TryParseSheetRow<T> tryParseRow,
        bool validateHeaders = true
    )
    {
        if (schema == null)
        {
            throw new ArgumentNullException(nameof(schema));
        }

        if (table == null)
        {
            throw new ArgumentNullException(nameof(table));
        }

        if (tryParseRow == null)
        {
            throw new ArgumentNullException(nameof(tryParseRow));
        }

        var problems = new List<ValidationProblem>();
        if (validateHeaders)
        {
            var diff = SchemaHeaderDiff.Compare(table, schema);
            if (!diff.IsValidForImport)
            {
                problems.Add(
                    new ValidationProblem(
                        schema.TableName,
                        1,
                        "(header)",
                        diff.ImportErrorCode,
                        diff.ToString()
                    )
                );
                return new MasterImportResult<T>(Array.Empty<T>(), new ValidationReport(problems));
            }
        }

        var records = new List<T>(table.Rows.Count);
        foreach (var row in table.Rows)
        {
            if (tryParseRow(row, out var record, out var rowReport))
            {
                records.Add(record!);
            }
            else
            {
                problems.AddRange(rowReport.Problems);
            }
        }

        AppendUniqueViolations(schema, table, problems);

        return new MasterImportResult<T>(records, new ValidationReport(problems));
    }

    static void AppendUniqueViolations(
        MasterSchema schema,
        SheetTable table,
        List<ValidationProblem> problems
    )
    {
        for (var columnIndex = 0; columnIndex < schema.Columns.Count; columnIndex++)
        {
            var column = schema.Columns[columnIndex];
            if (
                column.Validation?.Sources.Any(s => s.Kind == MasterFieldValidationKind.UniqueValue)
                != true
            )
            {
                continue;
            }

            var seen = new Dictionary<object, int>();
            foreach (var row in table.Rows)
            {
                if (
                    !MasterCellParser.TryNormalizeForComparison(
                        column,
                        row[columnIndex].Text,
                        out var key
                    )
                )
                {
                    continue;
                }

                if (seen.TryGetValue(key!, out var firstRow))
                {
                    problems.Add(
                        new ValidationProblem(
                            schema.TableName,
                            row.SheetRowNumber,
                            column.Name,
                            "Unique",
                            $"Duplicate value '{key}' (first seen at row {firstRow})."
                        )
                    );
                }
                else
                {
                    seen[key!] = row.SheetRowNumber;
                }
            }
        }
    }
}

public sealed class MasterImportResult<T>
{
    public MasterImportResult(IReadOnlyList<T> records, ValidationReport report)
    {
        Records = records;
        Report = report;
    }

    public IReadOnlyList<T> Records { get; }

    public ValidationReport Report { get; }

    public bool IsValid => Report.IsValid;
}
