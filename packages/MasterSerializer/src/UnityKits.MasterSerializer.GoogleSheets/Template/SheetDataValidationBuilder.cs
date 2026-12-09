using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Google.Apis.Sheets.v4.Data;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.GoogleSheets;

internal static class SheetDataValidationBuilder
{
    public static IReadOnlyList<Request> BuildRequests(
        MasterSchema schema,
        int sheetId,
        int? endDataRowIndexExclusive = null,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    )
    {
        var endDataRow = endDataRowIndexExclusive ?? GoogleSheetTemplateOptions.Default.EndDataRowIndexExclusive;
        var requests = new List<Request>();
        for (var i = 0; i < schema.Columns.Count; i++)
        {
            var validationRequest = BuildRequest(
                schema.Columns[i],
                sheetId,
                columnIndex: i,
                startDataRowIndex: 1,
                endDataRowIndex: endDataRow,
                schemasByTableName
            );
            if (validationRequest != null)
            {
                requests.Add(new Request { SetDataValidation = validationRequest });
            }
        }

        return requests;
    }

    public static SetDataValidationRequest? BuildRequest(
        MasterColumn column,
        int sheetId,
        int columnIndex,
        int startDataRowIndex,
        int endDataRowIndex,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    )
    {
        var rule = BuildRule(column, startDataRowIndex, endDataRowIndex, schemasByTableName);
        if (rule == null)
        {
            return null;
        }

        return new SetDataValidationRequest
        {
            Range = new GridRange
            {
                SheetId = sheetId,
                StartRowIndex = startDataRowIndex,
                EndRowIndex = endDataRowIndex,
                StartColumnIndex = columnIndex,
                EndColumnIndex = columnIndex + 1,
            },
            Rule = rule,
        };
    }

    static DataValidationRule? BuildRule(
        MasterColumn column,
        int startDataRowIndex,
        int endDataRowIndex,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName
    )
    {
        var constraints = column.Constraints;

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
                var columnLetters = SheetFormulaBuilder.ToColumnLetters(targetColumnIndex);
                var startRowNumber = startDataRowIndex + 1;
                // ONE_OF_RANGE requires a leading '=' formula; raw A1 ranges are rejected with HTTP 400 by the Sheets API.
                var rangeFormula =
                    $"={SheetFormulaBuilder.QuoteSheetTitle(referencedSchema.TableName)}!{columnLetters}{startRowNumber}:{columnLetters}{endDataRowIndex}";
                return new DataValidationRule
                {
                    Condition = new BooleanCondition
                    {
                        Type = "ONE_OF_RANGE",
                        Values = new List<ConditionValue> { new() { UserEnteredValue = rangeFormula } },
                    },
                    InputMessage = column.Hint,
                    ShowCustomUi = true,
                    Strict = true,
                };
            }
        }

        if (constraints.Choices is { Count: > 0 })
        {
            return new DataValidationRule
            {
                Condition = new BooleanCondition
                {
                    Type = "ONE_OF_LIST",
                    Values = constraints
                        .Choices.Select(choice => new ConditionValue { UserEnteredValue = choice })
                        .ToList(),
                },
                InputMessage = column.Hint,
                ShowCustomUi = true,
                Strict = true,
            };
        }

        if (column.ValueType == MasterValueType.Enum && column.EnumValues is { Count: > 0 })
        {
            return new DataValidationRule
            {
                Condition = new BooleanCondition
                {
                    Type = "ONE_OF_LIST",
                    Values = column
                        .EnumValues.Select(value => new ConditionValue { UserEnteredValue = value })
                        .ToList(),
                },
                InputMessage = column.Hint,
                ShowCustomUi = true,
                Strict = true,
            };
        }

        if (column.ValueType == MasterValueType.Boolean)
        {
            return new DataValidationRule
            {
                Condition = new BooleanCondition { Type = "BOOLEAN" },
                InputMessage = column.Hint,
                ShowCustomUi = false,
                Strict = true,
            };
        }

        if (constraints.MinValue.HasValue && constraints.MaxValue.HasValue)
        {
            return new DataValidationRule
            {
                Condition = new BooleanCondition
                {
                    Type = "NUMBER_BETWEEN",
                    Values = new List<ConditionValue>
                    {
                        new() { UserEnteredValue = constraints.MinValue.Value.ToString(CultureInfo.InvariantCulture) },
                        new() { UserEnteredValue = constraints.MaxValue.Value.ToString(CultureInfo.InvariantCulture) },
                    },
                },
                InputMessage = column.Hint,
                ShowCustomUi = false,
                Strict = false,
            };
        }

        if (!string.IsNullOrEmpty(column.Hint))
        {
            return new DataValidationRule
            {
                Condition = new BooleanCondition
                {
                    Type = "CUSTOM_FORMULA",
                    Values = new List<ConditionValue> { new() { UserEnteredValue = "=TRUE" } },
                },
                InputMessage = column.Hint,
                ShowCustomUi = false,
                Strict = false,
            };
        }

        return null;
    }
}
