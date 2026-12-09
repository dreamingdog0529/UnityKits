using System;
using System.Collections.Generic;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer;

internal static class MasterReferenceValidator
{
    public static void Validate(
        IReadOnlyList<MasterSchema> schemas,
        IReadOnlyDictionary<string, TableData> tablesByTableName,
        List<ValidationProblem> problems
    )
    {
        var schemasByTableName = new Dictionary<string, MasterSchema>(schemas.Count, StringComparer.Ordinal);
        for (var i = 0; i < schemas.Count; i++)
        {
            schemasByTableName[schemas[i].TableName] = schemas[i];
        }

        var keyCache = new Dictionary<(string TableName, string ColumnName), HashSet<string>>();

        for (var s = 0; s < schemas.Count; s++)
        {
            var schema = schemas[s];
            if (!tablesByTableName.TryGetValue(schema.TableName, out var table))
            {
                continue;
            }

            for (var columnIndex = 0; columnIndex < schema.Columns.Count; columnIndex++)
            {
                var column = schema.Columns[columnIndex];
                var targetTableName = column.Constraints.ReferenceTable;
                if (string.IsNullOrEmpty(targetTableName))
                {
                    continue;
                }

                if (!schemasByTableName.TryGetValue(targetTableName!, out var referencedSchema))
                {
                    problems.Add(
                        new ValidationProblem(
                            schema.TableName,
                            1,
                            column.Name,
                            "Reference",
                            $"Referenced table '{targetTableName}' is not registered."
                        )
                    );
                    continue;
                }

                if (!tablesByTableName.TryGetValue(targetTableName!, out var referencedTable))
                {
                    // Referenced table is registered, but skipped due to header mismatch.
                    continue;
                }

                var targetColumnName = string.IsNullOrEmpty(column.Constraints.ReferenceColumn)
                    ? referencedSchema.PrimaryKeyColumn
                    : column.Constraints.ReferenceColumn!;
                var targetColumnIndex = referencedSchema.IndexOfColumn(targetColumnName);
                if (targetColumnIndex < 0)
                {
                    problems.Add(
                        new ValidationProblem(
                            schema.TableName,
                            1,
                            column.Name,
                            "Reference",
                            $"Referenced column '{targetColumnName}' was not found on table '{targetTableName}'."
                        )
                    );
                    continue;
                }

                var cacheKey = (targetTableName!, targetColumnName);
                if (!keyCache.TryGetValue(cacheKey, out var knownKeys))
                {
                    var referencedColumn = referencedSchema.Columns[targetColumnIndex];
                    knownKeys = new HashSet<string>(StringComparer.Ordinal);
                    var refRows = referencedTable.Rows;
                    for (var r = 0; r < refRows.Count; r++)
                    {
                        if (
                            MasterCellParser.TryNormalizeKey(
                                referencedColumn,
                                refRows[r][targetColumnIndex].RawText,
                                out var key
                            )
                        )
                        {
                            knownKeys.Add(key);
                        }
                    }

                    keyCache[cacheKey] = knownKeys;
                }

                var rows = table.Rows;
                for (var r = 0; r < rows.Count; r++)
                {
                    var row = rows[r];
                    var raw = row[columnIndex].RawText.Trim();
                    if (raw.Length == 0)
                    {
                        continue;
                    }

                    if (
                        !MasterCellParser.TryNormalizeKey(column, raw, out var normalized)
                        || !knownKeys.Contains(normalized)
                    )
                    {
                        problems.Add(
                            new ValidationProblem(
                                schema.TableName,
                                row.RowNumber,
                                column.Name,
                                "Reference",
                                $"Value '{raw}' was not found in '{referencedSchema.TableName}.{targetColumnName}'."
                            )
                        );
                    }
                }
            }
        }
    }
}
