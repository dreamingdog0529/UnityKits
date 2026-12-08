using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Sheets.v4.Data;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.GoogleSheets;

internal static class SheetTemplateService
{
    const int FrozenHeaderRowCount = 1;
    const int DefaultGridColumnCount = 26;
    const int DefaultGridRowCount = 1000;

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
        GoogleSheetTemplateOptions? templateOptions,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    )
    {
        var (url, _) = await CreateSheetCoreAsync(
                sheets,
                spreadsheetId,
                schema,
                templateOptions,
                cancellationToken,
                schemasByTableName,
                sheetTitleOverride: null
            )
            .ConfigureAwait(false);
        return url;
    }

    public static async Task<(string Url, int SheetId)> CreateSheetCoreAsync(
        ISheetsService sheets,
        string spreadsheetId,
        MasterSchema schema,
        GoogleSheetTemplateOptions? templateOptions,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null,
        string? sheetTitleOverride = null,
        int? minimumRowCount = null
    )
    {
        if (schema == null)
        {
            throw new ArgumentNullException(nameof(schema));
        }

        templateOptions ??= GoogleSheetTemplateOptions.Default;
        var endDataRow = templateOptions.EndDataRowIndexExclusive;
        var requiredRowCount = Math.Max(DefaultGridRowCount, Math.Max(endDataRow, minimumRowCount ?? 0));
        var requiredColumnCount = Math.Max(DefaultGridColumnCount, schema.Columns.Count);
        var sheetTitle = string.IsNullOrEmpty(sheetTitleOverride) ? schema.TableName : sheetTitleOverride!;

        if (
            await SheetLifecycle
                .SheetExistsAsync(sheets, spreadsheetId, sheetTitle, cancellationToken)
                .ConfigureAwait(false)
        )
        {
            throw new InvalidOperationException($"Sheet '{sheetTitle}' already exists.");
        }

        var gridProperties = new GridProperties { RowCount = requiredRowCount, ColumnCount = requiredColumnCount };
        if (templateOptions.FreezeHeaderRow)
        {
            gridProperties.FrozenRowCount = FrozenHeaderRowCount;
        }

        var sheetProperties = new SheetProperties { Title = sheetTitle, GridProperties = gridProperties };

        var addSheetRequest = new BatchUpdateSpreadsheetRequest
        {
            Requests = new List<Request> { new() { AddSheet = new AddSheetRequest { Properties = sheetProperties } } },
        };
        var addSheetResponse = await sheets
            .BatchUpdateAsync(spreadsheetId, addSheetRequest, cancellationToken)
            .ConfigureAwait(false);
        var sheetId = addSheetResponse.Replies[0].AddSheet.Properties.SheetId
            ?? throw new InvalidOperationException($"Failed to obtain SheetId after adding sheet '{sheetTitle}'.");

        var notes = templateOptions.ApplyHeaderNotes ? SheetHeaderNoteBuilder.BuildHeaderNotes(schema.Columns) : null;
        var headerCells = new List<CellData>(schema.Columns.Count);
        for (var i = 0; i < schema.Columns.Count; i++)
        {
            headerCells.Add(
                new CellData
                {
                    UserEnteredValue = new ExtendedValue { StringValue = schema.Columns[i].Name },
                    Note = notes != null ? notes[i] : null,
                    UserEnteredFormat = new CellFormat
                    {
                        BackgroundColorStyle = new ColorStyle { RgbColor = _headerBackgroundColor },
                    },
                }
            );
        }

        var headerRange = new GridRange
        {
            SheetId = sheetId,
            StartRowIndex = 0,
            EndRowIndex = 1,
            StartColumnIndex = 0,
            EndColumnIndex = schema.Columns.Count,
        };
        var gridRange = new GridRange
        {
            SheetId = sheetId,
            StartRowIndex = 0,
            EndRowIndex = endDataRow,
            StartColumnIndex = 0,
            EndColumnIndex = schema.Columns.Count,
        };
        var gridBorder = new Border
        {
            Style = "SOLID",
            ColorStyle = new ColorStyle { RgbColor = _gridLineColor },
        };

        var updateFields = templateOptions.ApplyHeaderNotes
            ? "userEnteredValue,note,userEnteredFormat.backgroundColorStyle"
            : "userEnteredValue,userEnteredFormat.backgroundColorStyle";
        var requests = new List<Request>
        {
            new()
            {
                UpdateCells = new UpdateCellsRequest
                {
                    Range = headerRange,
                    Rows = new List<RowData> { new() { Values = headerCells } },
                    Fields = updateFields,
                },
            },
            new()
            {
                UpdateBorders = new UpdateBordersRequest
                {
                    Range = gridRange,
                    Left = gridBorder,
                    Right = gridBorder,
                    InnerVertical = gridBorder,
                },
            },
            new()
            {
                UpdateBorders = new UpdateBordersRequest { Range = headerRange, Bottom = gridBorder },
            },
            new()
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
                            EndColumnIndex = schema.Columns.Count,
                        },
                        RowProperties = new BandingProperties
                        {
                            FirstBandColorStyle = new ColorStyle { RgbColor = _firstBandColor },
                            SecondBandColorStyle = new ColorStyle { RgbColor = _secondBandColor },
                        },
                    },
                },
            },
        };

        if (templateOptions.ApplyDataValidation)
        {
            requests.AddRange(
                SheetDataValidationBuilder.BuildRequests(schema, sheetId, endDataRow, schemasByTableName)
            );
        }

        if (templateOptions.ApplyConditionalFormatting)
        {
            requests.AddRange(
                SheetConditionalFormatBuilder.BuildRequests(schema, sheetId, endDataRow, schemasByTableName)
            );
        }

        await sheets
            .BatchUpdateAsync(
                spreadsheetId,
                new BatchUpdateSpreadsheetRequest { Requests = requests },
                cancellationToken
            )
            .ConfigureAwait(false);
        return ($"https://docs.google.com/spreadsheets/d/{spreadsheetId}/edit#gid={sheetId}", sheetId);
    }

    public static async Task WriteRowsAsync(
        ISheetsService sheets,
        string spreadsheetId,
        MasterSchema schema,
        IReadOnlyList<TableRow> rows,
        CancellationToken cancellationToken,
        string? sheetTitleOverride = null
    )
    {
        if (rows.Count == 0)
        {
            return;
        }

        var sheetTitle = string.IsNullOrEmpty(sheetTitleOverride) ? schema.TableName : sheetTitleOverride!;
        var spreadsheet = await sheets.GetSpreadsheetAsync(spreadsheetId, cancellationToken).ConfigureAwait(false);
        var sheet = spreadsheet.Sheets?.FirstOrDefault(s => s.Properties.Title == sheetTitle)
            ?? throw new InvalidOperationException($"Sheet '{sheetTitle}' was not found.");
        var sheetId = sheet.Properties.SheetId
            ?? throw new InvalidOperationException($"SheetId missing for '{sheetTitle}'.");

        var rowData = new List<RowData>(rows.Count);
        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            var values = new List<CellData>(schema.Columns.Count);
            for (var c = 0; c < schema.Columns.Count; c++)
            {
                var text = row[c].RawText;
                values.Add(
                    text.Length == 0
                        ? new CellData()
                        : new CellData { UserEnteredValue = new ExtendedValue { StringValue = text } }
                );
            }

            rowData.Add(new RowData { Values = values });
        }

        var requests = new List<Request>();
        var resizeRequest = BuildGridResizeRequestIfNeeded(
            sheet.Properties,
            sheetId,
            requiredRowCount: 1 + rowData.Count,
            requiredColumnCount: schema.Columns.Count
        );
        if (resizeRequest != null)
        {
            requests.Add(resizeRequest);
        }

        requests.Add(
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
            }
        );

        await sheets
            .BatchUpdateAsync(
                spreadsheetId,
                new BatchUpdateSpreadsheetRequest { Requests = requests },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    public static async Task<string> AppendColumnsAsync(
        ISheetsService sheets,
        string spreadsheetId,
        MasterSchema schema,
        int startColumnIndex,
        GoogleSheetTemplateOptions? templateOptions,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    )
    {
        if (startColumnIndex < 0 || startColumnIndex >= schema.Columns.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(startColumnIndex));
        }

        templateOptions ??= GoogleSheetTemplateOptions.Default;
        var endDataRow = templateOptions.EndDataRowIndexExclusive;

        var spreadsheet = await sheets.GetSpreadsheetAsync(spreadsheetId, cancellationToken).ConfigureAwait(false);
        var sheet = spreadsheet.Sheets?.FirstOrDefault(s => s.Properties.Title == schema.TableName)
            ?? throw new InvalidOperationException($"Sheet '{schema.TableName}' was not found.");
        var sheetId = sheet.Properties.SheetId
            ?? throw new InvalidOperationException($"SheetId missing for '{schema.TableName}'.");

        var appendColumns = schema.Columns.Skip(startColumnIndex).ToList();
        var notes = templateOptions.ApplyHeaderNotes ? SheetHeaderNoteBuilder.BuildHeaderNotes(appendColumns) : null;

        var headerCells = new List<CellData>(appendColumns.Count);
        for (var i = 0; i < appendColumns.Count; i++)
        {
            headerCells.Add(
                new CellData
                {
                    UserEnteredValue = new ExtendedValue { StringValue = appendColumns[i].Name },
                    Note = notes != null ? notes[i] : null,
                    UserEnteredFormat = new CellFormat
                    {
                        BackgroundColorStyle = new ColorStyle { RgbColor = _headerBackgroundColor },
                    },
                }
            );
        }

        var updateFields = templateOptions.ApplyHeaderNotes
            ? "userEnteredValue,note,userEnteredFormat.backgroundColorStyle"
            : "userEnteredValue,userEnteredFormat.backgroundColorStyle";
        var requests = new List<Request>();
        var resizeRequest = BuildGridResizeRequestIfNeeded(
            sheet.Properties,
            sheetId,
            requiredRowCount: endDataRow,
            requiredColumnCount: schema.Columns.Count
        );
        if (resizeRequest != null)
        {
            requests.Add(resizeRequest);
        }

        requests.Add(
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
                        EndColumnIndex = startColumnIndex + appendColumns.Count,
                    },
                    Rows = new List<RowData> { new() { Values = headerCells } },
                    Fields = updateFields,
                },
            }
        );

        if (templateOptions.ApplyDataValidation)
        {
            for (var i = 0; i < appendColumns.Count; i++)
            {
                var validationRequest = SheetDataValidationBuilder.BuildRequest(
                    appendColumns[i],
                    sheetId,
                    startColumnIndex + i,
                    startDataRowIndex: 1,
                    endDataRowIndex: endDataRow,
                    schemasByTableName
                );
                if (validationRequest != null)
                {
                    requests.Add(new Request { SetDataValidation = validationRequest });
                }
            }
        }

        if (templateOptions.ApplyConditionalFormatting)
        {
            var pkIndex = schema.IndexOfColumn(schema.PrimaryKeyColumn);
            for (var i = 0; i < appendColumns.Count; i++)
            {
                var columnIndex = startColumnIndex + i;
                var formula = SheetFormulaBuilder.BuildViolationFormula(
                    appendColumns[i],
                    columnIndex,
                    startDataRowIndex: 1,
                    endDataRowIndex: endDataRow,
                    primaryKeyColumnIndex: pkIndex,
                    schemasByTableName: schemasByTableName
                );
                if (formula != null)
                {
                    requests.Add(
                        SheetConditionalFormatBuilder.BuildRuleRequest(
                            sheetId,
                            columnIndex,
                            endDataRow,
                            formula,
                            ruleIndex: 0
                        )
                    );
                }
            }
        }

        await sheets
            .BatchUpdateAsync(
                spreadsheetId,
                new BatchUpdateSpreadsheetRequest { Requests = requests },
                cancellationToken
            )
            .ConfigureAwait(false);
        return $"https://docs.google.com/spreadsheets/d/{spreadsheetId}/edit#gid={sheetId}";
    }

    static Request? BuildGridResizeRequestIfNeeded(
        SheetProperties properties,
        int sheetId,
        int requiredRowCount,
        int requiredColumnCount
    )
    {
        var currentRows = properties.GridProperties?.RowCount ?? DefaultGridRowCount;
        var currentCols = properties.GridProperties?.ColumnCount ?? DefaultGridColumnCount;
        if (currentRows >= requiredRowCount && currentCols >= requiredColumnCount)
        {
            return null;
        }

        return new Request
        {
            UpdateSheetProperties = new UpdateSheetPropertiesRequest
            {
                Properties = new SheetProperties
                {
                    SheetId = sheetId,
                    GridProperties = new GridProperties
                    {
                        RowCount = Math.Max(currentRows, requiredRowCount),
                        ColumnCount = Math.Max(currentCols, requiredColumnCount),
                    },
                },
                Fields = "gridProperties.rowCount,gridProperties.columnCount",
            },
        };
    }
}
