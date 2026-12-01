using System;
using System.Collections.Generic;
using System.Linq;
using Google.Apis.Sheets.v4.Data;
using MasterSheet.Core;

namespace MasterSheet.GoogleSync;

/// <summary>
/// スキーマのメタデータから、Sheets のデータ検証ルールを作ります。
/// 本物のデータ検証ルールが付くのは UI の種類（OneOfList のドロップダウンと Boolean のチェックボックス）だけです。
/// ほかの種類は条件付き書式で対応します（<see cref="SheetConditionalFormatBuilder"/> を見てください）。
/// UI でない検証でヒントがある場合は、InputMessage だけのために、必ず通る CUSTOM_FORMULA(=TRUE) のルールを付けます。
/// </summary>
public static class SheetDataValidationBuilder
{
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
            schemasByTableName
        );

    public static IReadOnlyList<Request> BuildRequests(
        IReadOnlyList<MasterFieldMetadata> metadata,
        int sheetId,
        int? endDataRowIndexExclusive = null,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    )
    {
        var endDataRow = endDataRowIndexExclusive
            ?? SheetTemplateOptions.Default.EndDataRowIndexExclusive;
        var requests = new List<Request>();
        for (var i = 0; i < metadata.Count; i++)
        {
            var validationRequest = BuildRequest(
                metadata[i],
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
        MasterFieldMetadata field,
        int sheetId,
        int columnIndex,
        int startDataRowIndex,
        int endDataRowIndex,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    )
    {
        if (field.Validation == null)
        {
            return null;
        }

        var rule = BuildRule(
            field.Validation,
            startDataRowIndex,
            endDataRowIndex,
            schemasByTableName
        );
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
        MasterFieldValidation validation,
        int startDataRowIndex,
        int endDataRowIndex,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName
    )
    {
        var uiSource = validation.Sources.FirstOrDefault(source =>
            source.Kind
                is MasterFieldValidationKind.OneOfList
                    or MasterFieldValidationKind.Boolean
                    or MasterFieldValidationKind.Reference
        );
        if (uiSource == null)
        {
            if (validation.Hint == null)
            {
                return null;
            }

            return new DataValidationRule
            {
                Condition = new BooleanCondition
                {
                    Type = "CUSTOM_FORMULA",
                    Values = new List<ConditionValue>
                    {
                        new ConditionValue { UserEnteredValue = "=TRUE" },
                    },
                },
                InputMessage = validation.Hint,
                ShowCustomUi = false,
                Strict = false,
            };
        }

        if (validation.Sources.Count > 1)
        {
            throw new ArgumentException(
                $"Validation kind '{uiSource.Kind}' cannot be combined with other validation sources.",
                nameof(validation)
            );
        }

        if (uiSource.Kind == MasterFieldValidationKind.OneOfList)
        {
            var choices = uiSource.Choices
                ?? throw new ArgumentException(
                    "OneOfList validation requires Choices.",
                    nameof(validation)
                );
            return new DataValidationRule
            {
                Condition = new BooleanCondition
                {
                    Type = "ONE_OF_LIST",
                    Values = choices
                        .Select(choice => new ConditionValue { UserEnteredValue = choice })
                        .ToList(),
                },
                InputMessage = validation.Hint,
                ShowCustomUi = true,
                Strict = true,
            };
        }

        if (uiSource.Kind == MasterFieldValidationKind.Boolean)
        {
            return new DataValidationRule
            {
                Condition = new BooleanCondition { Type = "BOOLEAN" },
                InputMessage = validation.Hint,
                ShowCustomUi = false,
                Strict = true,
            };
        }

        // Reference の場合: 参照先テーブル自身のタブにある主キー列の範囲をもとにしたドロップダウンにします。
        // こうすると、参照先マスターの行が変わっても選択肢が連動します（OneOfList の固定の
        // 選択肢とは違います）。ONE_OF_RANGE の userEnteredValue は数式でないといけないことは、実際の API で確認済みです。
        // つまり先頭に「=」が要ります。「=」なしの A1 範囲や引用符付きのものは 400 エラーで断られます。
        if (schemasByTableName == null)
        {
            throw new ArgumentException(
                "Reference validation requires schemasByTableName (the set of tables being synced together).",
                nameof(schemasByTableName)
            );
        }

        var referencedTableName = uiSource.ReferencedTableName
            ?? throw new ArgumentException(
                "Reference validation source is missing ReferencedTableName.",
                nameof(validation)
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

        var columnLetters = SheetFormulaBuilder.ToColumnLetters(referencedPrimaryKeyColumnIndex);
        var startRowNumber = startDataRowIndex + 1;
        var rangeFormula =
            $"='{referencedSchema.TableName}'!{columnLetters}{startRowNumber}:{columnLetters}{endDataRowIndex}";

        return new DataValidationRule
        {
            Condition = new BooleanCondition
            {
                Type = "ONE_OF_RANGE",
                Values = new List<ConditionValue>
                {
                    new ConditionValue { UserEnteredValue = rangeFormula },
                },
            },
            InputMessage = validation.Hint,
            ShowCustomUi = true,
            Strict = true,
        };
    }
}
