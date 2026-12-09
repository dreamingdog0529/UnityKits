using System.Collections.Generic;
using Google.Apis.Sheets.v4.Data;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.GoogleSheets;

internal static class SheetConditionalFormatBuilder
{
    static readonly Color _violationBackgroundColor = new()
    {
        Red = 0.957f,
        Green = 0.78f,
        Blue = 0.765f,
    };

    public static IReadOnlyList<Request> BuildRequests(
        MasterSchema schema,
        int sheetId,
        int? endDataRowIndexExclusive = null,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    )
    {
        var endDataRow = endDataRowIndexExclusive ?? GoogleSheetTemplateOptions.Default.EndDataRowIndexExclusive;
        var pkIndex = schema.IndexOfColumn(schema.PrimaryKeyColumn);
        var requests = new List<Request>();

        for (var i = 0; i < schema.Columns.Count; i++)
        {
            var formula = SheetFormulaBuilder.BuildViolationFormula(
                schema.Columns[i],
                columnIndex: i,
                startDataRowIndex: 1,
                endDataRowIndex: endDataRow,
                primaryKeyColumnIndex: pkIndex,
                schemasByTableName: schemasByTableName
            );
            if (formula == null)
            {
                continue;
            }

            requests.Add(BuildRuleRequest(sheetId, i, endDataRow, formula, requests.Count));
        }

        return requests;
    }

    public static Request BuildRuleRequest(
        int sheetId,
        int columnIndex,
        int endDataRowIndexExclusive,
        string formula,
        int ruleIndex
    ) =>
        new()
        {
            AddConditionalFormatRule = new AddConditionalFormatRuleRequest
            {
                Index = ruleIndex,
                Rule = new ConditionalFormatRule
                {
                    Ranges = new List<GridRange>
                    {
                        new()
                        {
                            SheetId = sheetId,
                            StartRowIndex = 1,
                            EndRowIndex = endDataRowIndexExclusive,
                            StartColumnIndex = columnIndex,
                            EndColumnIndex = columnIndex + 1,
                        },
                    },
                    BooleanRule = new BooleanRule
                    {
                        Condition = new BooleanCondition
                        {
                            Type = "CUSTOM_FORMULA",
                            Values = new List<ConditionValue> { new() { UserEnteredValue = formula } },
                        },
                        Format = new CellFormat
                        {
                            BackgroundColorStyle = new ColorStyle { RgbColor = _violationBackgroundColor },
                        },
                    },
                },
            },
        };
}
