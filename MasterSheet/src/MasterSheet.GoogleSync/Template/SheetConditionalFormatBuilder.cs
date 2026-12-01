using System.Collections.Generic;
using Google.Apis.Sheets.v4.Data;
using MasterSheet.Core;

namespace MasterSheet.GoogleSync;

public static class SheetConditionalFormatBuilder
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
    ) =>
        BuildRequests(
            schema.ToFieldMetadata(),
            sheetId,
            endDataRowIndexExclusive,
            schema.PrimaryKeyColumnIndex,
            schemasByTableName
        );

    public static IReadOnlyList<Request> BuildRequests(
        IReadOnlyList<MasterFieldMetadata> metadata,
        int sheetId,
        int? endDataRowIndexExclusive = null,
        int? primaryKeyColumnIndex = null,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    )
    {
        var endDataRow = endDataRowIndexExclusive
            ?? SheetTemplateOptions.Default.EndDataRowIndexExclusive;
        if (primaryKeyColumnIndex == null)
        {
            for (var i = 0; i < metadata.Count; i++)
            {
                if (metadata[i].IsPrimaryKey)
                {
                    primaryKeyColumnIndex = i;
                    break;
                }
            }
        }

        var requests = new List<Request>();
        for (var i = 0; i < metadata.Count; i++)
        {
            var validation = metadata[i].Validation;
            if (validation == null)
            {
                continue;
            }

            var formula = SheetFormulaBuilder.BuildViolationFormula(
                validation,
                columnIndex: i,
                startDataRowIndex: 1,
                endDataRowIndex: endDataRow,
                primaryKeyColumnIndex: primaryKeyColumnIndex,
                schemasByTableName: schemasByTableName
            );
            requests.Add(
                new Request
                {
                    AddConditionalFormatRule = new AddConditionalFormatRuleRequest
                    {
                        Index = requests.Count,
                        Rule = new ConditionalFormatRule
                        {
                            Ranges = new List<GridRange>
                            {
                                new GridRange
                                {
                                    SheetId = sheetId,
                                    StartRowIndex = 1,
                                    EndRowIndex = endDataRow,
                                    StartColumnIndex = i,
                                    EndColumnIndex = i + 1,
                                },
                            },
                            BooleanRule = new BooleanRule
                            {
                                Condition = new BooleanCondition
                                {
                                    Type = "CUSTOM_FORMULA",
                                    Values = new List<ConditionValue>
                                    {
                                        new ConditionValue { UserEnteredValue = formula },
                                    },
                                },
                                Format = new CellFormat
                                {
                                    BackgroundColorStyle = new ColorStyle
                                    {
                                        RgbColor = _violationBackgroundColor,
                                    },
                                },
                            },
                        },
                    },
                }
            );
        }

        return requests;
    }
}
