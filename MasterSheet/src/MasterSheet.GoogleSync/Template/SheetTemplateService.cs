using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Sheets.v4.Data;
using MasterSheet.Core;

namespace MasterSheet.GoogleSync;

public static class SheetTemplateService
{
    static readonly Color _headerBackgroundColor = new()
    {
        Red = 0.85f,
        Green = 0.85f,
        Blue = 0.85f,
    };
    static readonly Color _gridLineColor = new()
    {
        Red = 0f,
        Green = 0f,
        Blue = 0f,
    };
    static readonly Color _violationBackgroundColor = new()
    {
        Red = 0.957f,
        Green = 0.78f,
        Blue = 0.765f,
    };
    static readonly Color _firstBandColor = new()
    {
        Red = 1f,
        Green = 1f,
        Blue = 1f,
    };
    static readonly Color _secondBandColor = new()
    {
        Red = 0.953f,
        Green = 0.953f,
        Blue = 0.953f,
    };

    public static async Task<string> CreateSheetAsync(
        ISheetsService sheets,
        string spreadsheetId,
        MasterSchema schema,
        SheetTemplateOptions? templateOptions,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    )
    {
        if (schema == null)
        {
            throw new ArgumentNullException(nameof(schema));
        }

        if (string.IsNullOrWhiteSpace(schema.TableName))
        {
            throw new ArgumentException("Sheet title must not be empty.", nameof(schema));
        }

        templateOptions ??= SheetTemplateOptions.Default;
        var endDataRow = templateOptions.EndDataRowIndexExclusive;
        var sheetTitle = schema.TableName;
        var header = schema.HeaderLabels;

        if (
            await SheetLifecycle
                .SheetExistsAsync(sheets, spreadsheetId, sheetTitle, cancellationToken)
                .ConfigureAwait(false)
        )
        {
            throw new InvalidOperationException($"Sheet '{sheetTitle}' already exists.");
        }

        var addSheetRequest = new BatchUpdateSpreadsheetRequest
        {
            Requests = new List<Request>
            {
                new Request
                {
                    AddSheet = new AddSheetRequest
                    {
                        Properties = new SheetProperties { Title = sheetTitle },
                    },
                },
            },
        };
        var addSheetResponse = await sheets
            .BatchUpdateAsync(spreadsheetId, addSheetRequest, cancellationToken)
            .ConfigureAwait(false);
        var sheetId = addSheetResponse.Replies[0].AddSheet.Properties.SheetId
            ?? throw new InvalidOperationException(
                $"Failed to obtain SheetId after adding sheet '{sheetTitle}'."
            );

        var metadata = schema.ToFieldMetadata();
        var notes = SheetHeaderNoteBuilder.BuildHeaderNotes(metadata);
        var dataValidationRequests = SheetDataValidationBuilder.BuildRequests(
            metadata,
            sheetId,
            endDataRow,
            schemasByTableName
        );
        var conditionalFormatRequests = SheetConditionalFormatBuilder.BuildRequests(
            metadata,
            sheetId,
            endDataRow,
            schema.PrimaryKeyColumnIndex,
            schemasByTableName
        );

        var headerRow = new RowData
        {
            Values = header
                .Select(
                    (headerLabel, i) =>
                        new CellData
                        {
                            UserEnteredValue = new ExtendedValue { StringValue = headerLabel },
                            Note = notes[i],
                            UserEnteredFormat = new CellFormat
                            {
                                BackgroundColorStyle = new ColorStyle
                                {
                                    RgbColor = _headerBackgroundColor,
                                },
                            },
                        }
                )
                .ToList(),
        };
        var headerRange = new GridRange
        {
            SheetId = sheetId,
            StartRowIndex = 0,
            EndRowIndex = 1,
            StartColumnIndex = 0,
            EndColumnIndex = header.Count,
        };
        var gridRange = new GridRange
        {
            SheetId = sheetId,
            StartRowIndex = 0,
            EndRowIndex = endDataRow,
            StartColumnIndex = 0,
            EndColumnIndex = header.Count,
        };
        var gridBorder = new Border
        {
            Style = "SOLID",
            ColorStyle = new ColorStyle { RgbColor = _gridLineColor },
        };
        var updateCellsRequest = new BatchUpdateSpreadsheetRequest
        {
            Requests = new List<Request>
            {
                new Request
                {
                    UpdateCells = new UpdateCellsRequest
                    {
                        Range = headerRange,
                        Rows = new List<RowData> { headerRow },
                        Fields = "userEnteredValue,note,userEnteredFormat.backgroundColorStyle",
                    },
                },
                new Request
                {
                    UpdateBorders = new UpdateBordersRequest
                    {
                        Range = gridRange,
                        Left = gridBorder,
                        Right = gridBorder,
                        InnerVertical = gridBorder,
                    },
                },
                new Request
                {
                    UpdateBorders = new UpdateBordersRequest
                    {
                        Range = headerRange,
                        Bottom = gridBorder,
                    },
                },
                new Request
                {
                    AddBanding = new AddBandingRequest
                    {
                        BandedRange = new BandedRange
                        {
                            Range = new GridRange
                            {
                                SheetId = sheetId,
                                StartRowIndex = 1,
                                EndRowIndex = endDataRow,
                                StartColumnIndex = 0,
                                EndColumnIndex = header.Count,
                            },
                            RowProperties = new BandingProperties
                            {
                                FirstBandColorStyle = new ColorStyle { RgbColor = _firstBandColor },
                                SecondBandColorStyle = new ColorStyle
                                {
                                    RgbColor = _secondBandColor,
                                },
                            },
                        },
                    },
                },
            },
        };
        foreach (var dataValidationRequest in dataValidationRequests)
        {
            updateCellsRequest.Requests.Add(dataValidationRequest);
        }

        foreach (var conditionalFormatRequest in conditionalFormatRequests)
        {
            updateCellsRequest.Requests.Add(conditionalFormatRequest);
        }

        await sheets
            .BatchUpdateAsync(spreadsheetId, updateCellsRequest, cancellationToken)
            .ConfigureAwait(false);

        var readBack = await sheets
            .GetValuesAsync(spreadsheetId, $"'{sheetTitle}'!A1:Z1", cancellationToken)
            .ConfigureAwait(false);
        var readBackHeader =
            readBack.Values != null && readBack.Values.Count > 0
                ? string.Join(",", readBack.Values[0])
                : "(read-back was empty)";

        return $"[{sheetTitle}] spreadsheetId={spreadsheetId} sheetId={sheetId} "
            + $"readBackHeader={readBackHeader} "
            + $"url=https://docs.google.com/spreadsheets/d/{spreadsheetId}/edit#gid={sheetId}";
    }

    public static async Task WriteRowsAsync(
        ISheetsService sheets,
        string spreadsheetId,
        MasterSchema schema,
        IReadOnlyList<SheetRow> rows,
        CancellationToken cancellationToken
    )
    {
        if (schema == null)
        {
            throw new ArgumentNullException(nameof(schema));
        }

        if (rows == null)
        {
            throw new ArgumentNullException(nameof(rows));
        }

        if (rows.Count == 0)
        {
            return;
        }

        var spreadsheet = await sheets
            .GetSpreadsheetAsync(spreadsheetId, cancellationToken)
            .ConfigureAwait(false);
        var sheet = spreadsheet.Sheets?.FirstOrDefault(s => s.Properties.Title == schema.TableName)
            ?? throw new InvalidOperationException($"Sheet '{schema.TableName}' was not found.");
        var sheetId = sheet.Properties.SheetId
            ?? throw new InvalidOperationException($"SheetId missing for '{schema.TableName}'.");

        var rowData = new List<RowData>(rows.Count);
        foreach (var row in rows)
        {
            var values = new List<CellData>(schema.Columns.Count);
            for (var i = 0; i < schema.Columns.Count; i++)
            {
                var text = row[i].Text;
                values.Add(
                    string.IsNullOrEmpty(text)
                        ? new CellData()
                        : new CellData
                        {
                            UserEnteredValue = new ExtendedValue { StringValue = text },
                        }
                );
            }

            rowData.Add(new RowData { Values = values });
        }

        var request = new BatchUpdateSpreadsheetRequest
        {
            Requests = new List<Request>
            {
                new Request
                {
                    UpdateCells = new UpdateCellsRequest
                    {
                        Range = new GridRange
                        {
                            SheetId = sheetId,
                            StartRowIndex = 1,
                            EndRowIndex = 1 + rowData.Count,
                            StartColumnIndex = 0,
                            EndColumnIndex = schema.Columns.Count,
                        },
                        Rows = rowData,
                        Fields = "userEnteredValue",
                    },
                },
            },
        };
        await sheets
            .BatchUpdateAsync(spreadsheetId, request, cancellationToken)
            .ConfigureAwait(false);
    }

    public static async Task<string> AppendColumnsAsync(
        ISheetsService sheets,
        string spreadsheetId,
        MasterSchema schema,
        int startColumnIndex,
        SheetTemplateOptions? templateOptions,
        CancellationToken cancellationToken
    )
    {
        if (schema == null)
        {
            throw new ArgumentNullException(nameof(schema));
        }

        if (startColumnIndex < 0 || startColumnIndex >= schema.HeaderLabels.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(startColumnIndex));
        }

        templateOptions ??= SheetTemplateOptions.Default;
        var endDataRow = templateOptions.EndDataRowIndexExclusive;

        var spreadsheet = await sheets
            .GetSpreadsheetAsync(spreadsheetId, cancellationToken)
            .ConfigureAwait(false);
        var sheet = spreadsheet.Sheets?.FirstOrDefault(s => s.Properties.Title == schema.TableName)
            ?? throw new InvalidOperationException($"Sheet '{schema.TableName}' was not found.");
        var sheetId = sheet.Properties.SheetId
            ?? throw new InvalidOperationException($"SheetId missing for '{schema.TableName}'.");

        var allMetadata = schema.ToFieldMetadata();
        var appendMetadata = allMetadata.Skip(startColumnIndex).ToList();
        var appendLabels = schema.HeaderLabels.Skip(startColumnIndex).ToList();
        var notes = SheetHeaderNoteBuilder.BuildHeaderNotes(appendMetadata);

        var headerCells = appendLabels
            .Select(
                (label, i) =>
                    new CellData
                    {
                        UserEnteredValue = new ExtendedValue { StringValue = label },
                        Note = notes[i],
                        UserEnteredFormat = new CellFormat
                        {
                            BackgroundColorStyle = new ColorStyle
                            {
                                RgbColor = _headerBackgroundColor,
                            },
                        },
                    }
            )
            .ToList();

        var requests = new List<Request>
        {
            new Request
            {
                UpdateCells = new UpdateCellsRequest
                {
                    Range = new GridRange
                    {
                        SheetId = sheetId,
                        StartRowIndex = 0,
                        EndRowIndex = 1,
                        StartColumnIndex = startColumnIndex,
                        EndColumnIndex = startColumnIndex + appendLabels.Count,
                    },
                    Rows = new List<RowData> { new RowData { Values = headerCells } },
                    Fields = "userEnteredValue,note,userEnteredFormat.backgroundColorStyle",
                },
            },
        };

        for (var i = 0; i < appendMetadata.Count; i++)
        {
            var columnIndex = startColumnIndex + i;
            var validationRequest = SheetDataValidationBuilder.BuildRequest(
                appendMetadata[i],
                sheetId,
                columnIndex,
                startDataRowIndex: 1,
                endDataRowIndex: endDataRow
            );
            if (validationRequest != null)
            {
                requests.Add(new Request { SetDataValidation = validationRequest });
            }
        }

        int? primaryKeyColumnIndex = schema.PrimaryKeyColumnIndex;
        for (var i = 0; i < appendMetadata.Count; i++)
        {
            var validation = appendMetadata[i].Validation;
            if (validation == null)
            {
                continue;
            }

            var columnIndex = startColumnIndex + i;
            var formula = SheetFormulaBuilder.BuildViolationFormula(
                validation,
                columnIndex,
                startDataRowIndex: 1,
                endDataRowIndex: endDataRow,
                primaryKeyColumnIndex: primaryKeyColumnIndex
            );
            requests.Add(
                new Request
                {
                    AddConditionalFormatRule = new AddConditionalFormatRuleRequest
                    {
                        Index = 0,
                        Rule = new ConditionalFormatRule
                        {
                            Ranges = new List<GridRange>
                            {
                                new GridRange
                                {
                                    SheetId = sheetId,
                                    StartRowIndex = 1,
                                    EndRowIndex = endDataRow,
                                    StartColumnIndex = columnIndex,
                                    EndColumnIndex = columnIndex + 1,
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

        await sheets
            .BatchUpdateAsync(
                spreadsheetId,
                new BatchUpdateSpreadsheetRequest { Requests = requests },
                cancellationToken
            )
            .ConfigureAwait(false);

        return $"[{schema.TableName}] appended columns [{string.Join(", ", appendLabels)}] starting at index {startColumnIndex}.";
    }
}
