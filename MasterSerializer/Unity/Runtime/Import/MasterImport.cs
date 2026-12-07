using System;
using System.Collections.Generic;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer;

internal static class MasterImport
{
    const int HeaderRowNumber = 1;

    public static bool ValidateHeaders(MasterSchema schema, TableData table, List<ValidationProblem> problems)
    {
        var diff = SchemaHeaderDiff.Compare(table, schema);
        if (diff.IsImportable)
        {
            return true;
        }

        problems.Add(
            new ValidationProblem(schema.TableName, HeaderRowNumber, "(header)", diff.ImportErrorCode, diff.ToString())
        );
        return false;
    }

    public static void ValidatePrimaryKeyUniqueness(
        MasterSchema schema,
        TableData table,
        List<ValidationProblem> problems
    )
    {
        var pkIndex = schema.PrimaryKeyColumnIndex;
        var pkColumn = schema.Columns[pkIndex];
        var seen = new Dictionary<string, int>(table.Rows.Count, StringComparer.Ordinal);
        var rows = table.Rows;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (!MasterCellParser.TryNormalizeKey(pkColumn, row[pkIndex].RawText, out var key))
            {
                continue;
            }

            if (seen.TryGetValue(key, out var firstRow))
            {
                problems.Add(
                    new ValidationProblem(
                        schema.TableName,
                        row.RowNumber,
                        pkColumn.Name,
                        "Unique",
                        $"Duplicate value '{key}' (first seen at row {firstRow})."
                    )
                );
            }
            else
            {
                seen[key] = row.RowNumber;
            }
        }
    }

    public static void ValidateSchemaOnly(MasterSchema schema, TableData table, List<ValidationProblem> problems)
    {
        if (!ValidateHeaders(schema, table, problems))
        {
            return;
        }

        var columns = schema.Columns;
        var rows = table.Rows;
        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            for (var c = 0; c < columns.Count; c++)
            {
                var column = columns[c];
                if (!MasterCellParser.TryValidateCell(row[c], column, out var errorCode, out var errorMessage))
                {
                    problems.Add(
                        new ValidationProblem(schema.TableName, row.RowNumber, column.Name, errorCode!, errorMessage!)
                    );
                }
            }
        }

        ValidatePrimaryKeyUniqueness(schema, table, problems);
    }
}
