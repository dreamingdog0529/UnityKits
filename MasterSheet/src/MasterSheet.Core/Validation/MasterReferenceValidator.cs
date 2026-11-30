using System;
using System.Collections.Generic;
using System.Linq;

namespace MasterSheet.Core;

public static class MasterReferenceValidator
{
    public static IReadOnlyList<ValidationProblem> Validate(
        MasterRegistry registry,
        IReadOnlyDictionary<string, SheetTable> tablesByTableName
    )
    {
        if (registry == null)
        {
            throw new ArgumentNullException(nameof(registry));
        }

        if (tablesByTableName == null)
        {
            throw new ArgumentNullException(nameof(tablesByTableName));
        }

        var problems = new List<ValidationProblem>();
        foreach (var binding in registry.Bindings)
        {
            var schema = binding.Schema;
            var table = tablesByTableName[schema.TableName];

            for (var columnIndex = 0; columnIndex < schema.Columns.Count; columnIndex++)
            {
                var column = schema.Columns[columnIndex];
                var referenceSource = column.Validation?.Sources.FirstOrDefault(s =>
                    s.Kind == MasterFieldValidationKind.Reference
                );
                if (referenceSource == null)
                {
                    continue;
                }

                var referencedSchema = registry[referenceSource.ReferencedTableName!].Schema;
                var referencedPrimaryKeyColumnIndex = referencedSchema.PrimaryKeyColumnIndex
                    ?? throw new InvalidOperationException(
                        $"Referenced table '{referencedSchema.TableName}' has no primary key column."
                    );
                var referencedTable = tablesByTableName[referencedSchema.TableName];

                var referencedColumn = referencedSchema.Columns[referencedPrimaryKeyColumnIndex];
                var knownKeys = new HashSet<object>();
                foreach (var referencedRow in referencedTable.Rows)
                {
                    if (
                        MasterCellParser.TryNormalizeForComparison(
                            referencedColumn,
                            referencedRow[referencedPrimaryKeyColumnIndex].Text,
                            out var key
                        )
                    )
                    {
                        knownKeys.Add(key!);
                    }
                }

                foreach (var row in table.Rows)
                {
                    var text = row[columnIndex].Text?.Trim();
                    if (string.IsNullOrEmpty(text))
                    {
                        continue;
                    }

                    if (
                        !MasterCellParser.TryNormalizeForComparison(column, text, out var value)
                        || !knownKeys.Contains(value!)
                    )
                    {
                        problems.Add(
                            new ValidationProblem(
                                schema.TableName,
                                row.SheetRowNumber,
                                column.Name,
                                "Reference",
                                $"Value '{text}' was not found in '{referencedSchema.TableName}'."
                            )
                        );
                    }
                }
            }
        }

        return problems;
    }
}
