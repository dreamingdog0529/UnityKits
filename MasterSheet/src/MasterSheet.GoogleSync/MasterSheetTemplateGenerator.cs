using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Sheets.v4.Data;
using MasterSheet.Core;
using MasterSheet.GoogleDrive;

namespace MasterSheet.GoogleSync;

public static class MasterSheetTemplateGenerator
{
    public static async Task<bool> SheetExistsAsync(
        GoogleAuthOptions authOptions,
        string spreadsheetId,
        string sheetTitle,
        CancellationToken cancellationToken
    )
    {
        var sheets = await ResolveSheetsAsync(authOptions, cancellationToken).ConfigureAwait(false);
        return await SheetLifecycle
            .SheetExistsAsync(sheets, spreadsheetId, sheetTitle, cancellationToken)
            .ConfigureAwait(false);
    }

    public static Task<string> CreateSheetAsync(
        GoogleAuthOptions authOptions,
        string spreadsheetId,
        MasterSchema schema,
        CancellationToken cancellationToken
    ) =>
        CreateSheetAsync(
            authOptions,
            spreadsheetId,
            schema,
            templateOptions: null,
            cancellationToken
        );

    public static Task<string> CreateSheetAsync(
        GoogleAuthOptions authOptions,
        string spreadsheetId,
        MasterSchema schema,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName
    ) =>
        CreateSheetAsync(
            authOptions,
            spreadsheetId,
            schema,
            templateOptions: null,
            cancellationToken,
            schemasByTableName
        );

    public static async Task<string> CreateSheetAsync(
        GoogleAuthOptions authOptions,
        string spreadsheetId,
        MasterSchema schema,
        SheetTemplateOptions? templateOptions,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    )
    {
        var sheets = await ResolveSheetsAsync(authOptions, cancellationToken).ConfigureAwait(false);
        return await SheetTemplateService
            .CreateSheetAsync(
                sheets,
                spreadsheetId,
                schema,
                templateOptions,
                cancellationToken,
                schemasByTableName
            )
            .ConfigureAwait(false);
    }

    public static async Task DeleteSheetAsync(
        GoogleAuthOptions authOptions,
        string spreadsheetId,
        string sheetTitle,
        CancellationToken cancellationToken
    )
    {
        var sheets = await ResolveSheetsAsync(authOptions, cancellationToken).ConfigureAwait(false);
        await SheetLifecycle
            .DeleteSheetAsync(sheets, spreadsheetId, sheetTitle, cancellationToken)
            .ConfigureAwait(false);
    }

    public static Task<string> AppendColumnsAsync(
        GoogleAuthOptions authOptions,
        string spreadsheetId,
        MasterSchema schema,
        int startColumnIndex,
        CancellationToken cancellationToken
    ) =>
        AppendColumnsAsync(
            authOptions,
            spreadsheetId,
            schema,
            startColumnIndex,
            templateOptions: null,
            cancellationToken
        );

    public static async Task<string> AppendColumnsAsync(
        GoogleAuthOptions authOptions,
        string spreadsheetId,
        MasterSchema schema,
        int startColumnIndex,
        SheetTemplateOptions? templateOptions,
        CancellationToken cancellationToken
    )
    {
        var sheets = await ResolveSheetsAsync(authOptions, cancellationToken).ConfigureAwait(false);
        return await SheetTemplateService
            .AppendColumnsAsync(
                sheets,
                spreadsheetId,
                schema,
                startColumnIndex,
                templateOptions,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    public static async Task RemoveEmptyDefaultSheetsAsync(
        GoogleAuthOptions authOptions,
        string spreadsheetId,
        CancellationToken cancellationToken
    )
    {
        var sheets = await ResolveSheetsAsync(authOptions, cancellationToken).ConfigureAwait(false);
        await SheetLifecycle
            .RemoveEmptyDefaultSheetsAsync(sheets, spreadsheetId, cancellationToken)
            .ConfigureAwait(false);
    }

    public static string BuildHeaderNote(MasterFieldMetadata field) =>
        SheetHeaderNoteBuilder.BuildHeaderNote(field);

    public static IReadOnlyList<string> BuildHeaderNotes(MasterSchema schema) =>
        SheetHeaderNoteBuilder.BuildHeaderNotes(schema);

    public static IReadOnlyList<string> BuildHeaderNotes(
        IReadOnlyList<MasterFieldMetadata> metadata
    ) => SheetHeaderNoteBuilder.BuildHeaderNotes(metadata);

    public static IReadOnlyList<Request> BuildDataValidationRequests(
        MasterSchema schema,
        int sheetId,
        int? endDataRowIndexExclusive = null,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    ) =>
        SheetDataValidationBuilder.BuildRequests(
            schema,
            sheetId,
            endDataRowIndexExclusive,
            schemasByTableName
        );

    public static IReadOnlyList<Request> BuildDataValidationRequests(
        IReadOnlyList<MasterFieldMetadata> metadata,
        int sheetId,
        int? endDataRowIndexExclusive = null,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    ) =>
        SheetDataValidationBuilder.BuildRequests(
            metadata,
            sheetId,
            endDataRowIndexExclusive,
            schemasByTableName
        );

    public static SetDataValidationRequest? BuildDataValidationRequest(
        MasterFieldMetadata field,
        int sheetId,
        int columnIndex,
        int startDataRowIndex,
        int endDataRowIndex,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    ) =>
        SheetDataValidationBuilder.BuildRequest(
            field,
            sheetId,
            columnIndex,
            startDataRowIndex,
            endDataRowIndex,
            schemasByTableName
        );

    public static IReadOnlyList<Request> BuildConditionalFormatRequests(
        MasterSchema schema,
        int sheetId,
        int? endDataRowIndexExclusive = null,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    ) =>
        SheetConditionalFormatBuilder.BuildRequests(
            schema,
            sheetId,
            endDataRowIndexExclusive,
            schemasByTableName
        );

    public static IReadOnlyList<Request> BuildConditionalFormatRequests(
        IReadOnlyList<MasterFieldMetadata> metadata,
        int sheetId,
        int? endDataRowIndexExclusive = null,
        int? primaryKeyColumnIndex = null,
        IReadOnlyDictionary<string, MasterSchema>? schemasByTableName = null
    ) =>
        SheetConditionalFormatBuilder.BuildRequests(
            metadata,
            sheetId,
            endDataRowIndexExclusive,
            primaryKeyColumnIndex,
            schemasByTableName
        );

    public static string ToColumnLetters(int columnIndex) =>
        SheetFormulaBuilder.ToColumnLetters(columnIndex);

    static async Task<ISheetsService> ResolveSheetsAsync(
        GoogleAuthOptions authOptions,
        CancellationToken cancellationToken
    )
    {
        var service = await GoogleSheetsAuth
            .GetOrCreateSharedAsync(authOptions, cancellationToken)
            .ConfigureAwait(false);
        return new GoogleSheetsServiceAdapter(service);
    }
}
