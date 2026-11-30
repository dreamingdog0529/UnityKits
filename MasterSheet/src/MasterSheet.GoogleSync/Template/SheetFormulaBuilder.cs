using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MasterSheet.Core;

namespace MasterSheet.GoogleSync;

public static class SheetFormulaBuilder
{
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
            letters.Add((char)('A' + n % 26));
            n = n / 26 - 1;
        } while (n >= 0);

        letters.Reverse();
        return new string(letters.ToArray());
    }

    public static string BuildBareExpression(
        MasterFieldValidationSource source,
        int columnIndex,
        int startDataRowIndex
    )
    {
        var cellReference = $"{ToColumnLetters(columnIndex)}{startDataRowIndex + 1}";
        switch (source.Kind)
        {
            case MasterFieldValidationKind.DateIsValid:
                return $"ISDATE({cellReference})";

            case MasterFieldValidationKind.NumberBetween:
                var min = source.Min
                    ?? throw new ArgumentException(
                        "NumberBetween validation requires Min.",
                        nameof(source)
                    );
                var max = source.Max
                    ?? throw new ArgumentException(
                        "NumberBetween validation requires Max.",
                        nameof(source)
                    );
                return $"AND({cellReference}>={min.ToString(CultureInfo.InvariantCulture)},{cellReference}<={max.ToString(CultureInfo.InvariantCulture)})";

            case MasterFieldValidationKind.CustomRegex:
                var pattern = source.Pattern
                    ?? throw new ArgumentException(
                        "CustomRegex validation requires Pattern.",
                        nameof(source)
                    );
                var escapedPattern = pattern.Replace("\"", "\"\"");
                return $"REGEXMATCH(TO_TEXT({cellReference}),\"{escapedPattern}\")";

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(source),
                    source.Kind,
                    "Unsupported master field validation kind."
                );
        }
    }

    // 空白チェックでは ISBLANK ではなく `cell=""` を使います。貼り付けられた空白は空文字列に
    // なって、ISBLANK はそれに FALSE を返すからです。空白でないことの違反チェックは、いつも
    // `cell<>""` で守ります。空のセルは数値の比較では 0 として扱われてしまうからです。
    public static string BuildViolationFormula(
        MasterFieldValidation validation,
        int columnIndex,
        int startDataRowIndex,
        int endDataRowIndex,
        int? primaryKeyColumnIndex,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    )
    {
        var startRowNumber = startDataRowIndex + 1;
        var cellReference = $"{ToColumnLetters(columnIndex)}{startRowNumber}";

        string? requiredViolation = null;
        var coreExpressions = new List<string>();
        foreach (var source in validation.Sources)
        {
            if (source.Kind == MasterFieldValidationKind.NotBlank)
            {
                if (primaryKeyColumnIndex == null)
                {
                    throw new ArgumentException(
                        "NotBlank validation requires a primary key column index.",
                        nameof(primaryKeyColumnIndex)
                    );
                }

                requiredViolation =
                    $"AND({cellReference}=\"\",${ToColumnLetters(primaryKeyColumnIndex.Value)}{startRowNumber}<>\"\")";
            }
            else
            {
                coreExpressions.Add(
                    BuildCoreExpression(
                        source,
                        columnIndex,
                        startDataRowIndex,
                        endDataRowIndex,
                        schemasByTableName
                    )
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
            _ => throw new ArgumentException(
                "Validation must contain at least one source.",
                nameof(validation)
            ),
        };
    }

    static string BuildCoreExpression(
        MasterFieldValidationSource source,
        int columnIndex,
        int startDataRowIndex,
        int endDataRowIndex,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    )
    {
        var columnLetters = ToColumnLetters(columnIndex);
        var startRowNumber = startDataRowIndex + 1;
        var cellReference = $"{columnLetters}{startRowNumber}";
        switch (source.Kind)
        {
            case MasterFieldValidationKind.DateIsValid:
            case MasterFieldValidationKind.NumberBetween:
            case MasterFieldValidationKind.CustomRegex:
                return BuildBareExpression(source, columnIndex, startDataRowIndex);

            case MasterFieldValidationKind.UniqueValue:
                return $"COUNTIF(${columnLetters}${startRowNumber}:${columnLetters}${endDataRowIndex},{cellReference})=1";

            case MasterFieldValidationKind.OneOfList:
                var choices = source.Choices
                    ?? throw new ArgumentException(
                        "OneOfList validation requires Choices.",
                        nameof(source)
                    );
                return $"OR({string.Join(",", choices.Select(choice => $"{cellReference}=\"{choice.Replace("\"", "\"\"")}\""))})";

            case MasterFieldValidationKind.Boolean:
                return $"OR({cellReference}=TRUE,{cellReference}=FALSE)";

            case MasterFieldValidationKind.Reference:
                if (schemasByTableName == null)
                {
                    throw new ArgumentException(
                        "Reference validation requires schemasByTableName (the set of tables being synced together).",
                        nameof(schemasByTableName)
                    );
                }

                var referencedTableName = source.ReferencedTableName
                    ?? throw new ArgumentException(
                        "Reference validation source is missing ReferencedTableName.",
                        nameof(source)
                    );

                if (!schemasByTableName.TryGetValue(referencedTableName, out var referencedSchema))
                {
                    throw new ArgumentException(
                        $"Referenced table '{referencedTableName}' was not found among the tables being synced in this run (cross-namespace/spreadsheet references are not supported).",
                        nameof(schemasByTableName)
                    );
                }

                var referencedPrimaryKeyColumnIndex = referencedSchema.PrimaryKeyColumnIndex
                    ?? throw new InvalidOperationException(
                        $"Referenced table '{referencedTableName}' has no primary key column."
                    );
                var referencedColumnLetters = ToColumnLetters(referencedPrimaryKeyColumnIndex);
                return $"COUNTIF('{referencedSchema.TableName}'!${referencedColumnLetters}${startRowNumber}:${referencedColumnLetters}${endDataRowIndex},{cellReference})>0";

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(source),
                    source.Kind,
                    "Unsupported master field validation kind."
                );
        }
    }
}
