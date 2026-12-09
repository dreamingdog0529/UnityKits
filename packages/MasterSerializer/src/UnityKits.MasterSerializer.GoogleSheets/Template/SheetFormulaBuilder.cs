using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.GoogleSheets;

internal static class SheetFormulaBuilder
{
    const int AlphabetLength = 26;

    public static string QuoteSheetTitle(string sheetTitle) => $"'{sheetTitle.Replace("'", "''")}'";

    public static string ToColumnLetters(int columnIndex)
    {
        if (columnIndex < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(columnIndex),
                columnIndex,
                "Column index must not be negative."
            );
        }

        var letters = new List<char>();
        var n = columnIndex;
        do
        {
            letters.Add((char)('A' + n % AlphabetLength));
            n = n / AlphabetLength - 1;
        } while (n >= 0);

        letters.Reverse();
        return new string(letters.ToArray());
    }

    // Use cell="" instead of ISBLANK because pasted whitespace becomes an empty string where ISBLANK returns FALSE.
    // Guard non-blank checks with cell<>"" because empty cells evaluate as 0 in numeric comparisons.
    public static string? BuildViolationFormula(
        MasterColumn column,
        int columnIndex,
        int startDataRowIndex,
        int endDataRowIndex,
        int primaryKeyColumnIndex,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    )
    {
        var columnLetters = ToColumnLetters(columnIndex);
        var startRowNumber = startDataRowIndex + 1;
        var cellReference = $"{columnLetters}{startRowNumber}";
        var constraints = column.Constraints;

        string? requiredViolation = null;
        if (constraints.IsRequired)
        {
            requiredViolation =
                $"AND({cellReference}=\"\",${ToColumnLetters(primaryKeyColumnIndex)}{startRowNumber}<>\"\")";
        }

        var coreExpressions = new List<string>();
        if (column.ValueType == MasterValueType.DateTime)
        {
            coreExpressions.Add($"ISDATE({cellReference})");
        }
        else if (column.ValueType == MasterValueType.Boolean)
        {
            coreExpressions.Add($"OR({cellReference}=TRUE,{cellReference}=FALSE)");
        }
        else if (column.ValueType == MasterValueType.Enum && column.EnumValues is { Count: > 0 })
        {
            coreExpressions.Add(
                $"OR({string.Join(",", column.EnumValues.Select(v => $"{cellReference}=\"{EscapeFormulaString(v)}\""))})"
            );
        }

        if (constraints.MinValue.HasValue && constraints.MaxValue.HasValue)
        {
            var min = constraints.MinValue.Value.ToString(CultureInfo.InvariantCulture);
            var max = constraints.MaxValue.Value.ToString(CultureInfo.InvariantCulture);
            coreExpressions.Add($"AND({cellReference}>={min},{cellReference}<={max})");
        }
        else if (constraints.MinValue.HasValue)
        {
            var min = constraints.MinValue.Value.ToString(CultureInfo.InvariantCulture);
            coreExpressions.Add($"{cellReference}>={min}");
        }
        else if (constraints.MaxValue.HasValue)
        {
            var max = constraints.MaxValue.Value.ToString(CultureInfo.InvariantCulture);
            coreExpressions.Add($"{cellReference}<={max}");
        }

        if (constraints.Choices is { Count: > 0 })
        {
            coreExpressions.Add(
                $"OR({string.Join(",", constraints.Choices.Select(choice => $"{cellReference}=\"{EscapeFormulaString(choice)}\""))})"
            );
        }

        if (!string.IsNullOrEmpty(constraints.Pattern))
        {
            coreExpressions.Add(
                $"REGEXMATCH(TO_TEXT({cellReference}),\"{EscapeFormulaString(constraints.Pattern!)}\")"
            );
        }

        if (column.IsPrimaryKey)
        {
            coreExpressions.Add(
                $"COUNTIF(${columnLetters}${startRowNumber}:${columnLetters}${endDataRowIndex},{cellReference})=1"
            );
        }

        if (
            !string.IsNullOrEmpty(constraints.ReferenceTable)
            && schemasByTableName != null
            && schemasByTableName.TryGetValue(constraints.ReferenceTable!, out var referencedSchema)
        )
        {
            var targetColumnName = string.IsNullOrEmpty(constraints.ReferenceColumn)
                ? referencedSchema.PrimaryKeyColumn
                : constraints.ReferenceColumn!;
            var targetColumnIndex = referencedSchema.IndexOfColumn(targetColumnName);
            if (targetColumnIndex >= 0)
            {
                var referencedColumnLetters = ToColumnLetters(targetColumnIndex);
                coreExpressions.Add(
                    $"COUNTIF({QuoteSheetTitle(referencedSchema.TableName)}!${referencedColumnLetters}${startRowNumber}:${referencedColumnLetters}${endDataRowIndex},{cellReference})>0"
                );
            }
        }

        var nonBlankViolation = coreExpressions.Count switch
        {
            0 => null,
            1 => $"AND({cellReference}<>\"\",NOT({coreExpressions[0]}))",
            _ => $"AND({cellReference}<>\"\",NOT(AND({string.Join(",", coreExpressions)})))",
        };

        return (requiredViolation, nonBlankViolation) switch
        {
            (not null, not null) => $"=OR({requiredViolation},{nonBlankViolation})",
            (not null, null) => $"={requiredViolation}",
            (null, not null) => $"={nonBlankViolation}",
            _ => null,
        };
    }

    static string EscapeFormulaString(string value) => value.Replace("\"", "\"\"");
}
