using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MasterSheet.Core;
using MasterSheet.GoogleDrive;

namespace MasterSheet.GoogleSync;

public static class SheetDownloader
{
    public static async Task<SheetTable> DownloadTableAsync(
        GoogleAuthOptions authOptions,
        string spreadsheetId,
        MasterSchema schema,
        CancellationToken cancellationToken
    )
    {
        var service = await GoogleSheetsAuth
            .GetOrCreateSharedAsync(authOptions, cancellationToken)
            .ConfigureAwait(false);
        return await DownloadTableAsync(
                new GoogleSheetsServiceAdapter(service),
                spreadsheetId,
                schema,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    public static async Task<SheetTable> DownloadTableAsync(
        ISheetsService sheets,
        string spreadsheetId,
        MasterSchema schema,
        CancellationToken cancellationToken
    )
    {
        var endColumn = SheetFormulaBuilder.ToColumnLetters(schema.ColumnNames.Count - 1);
        var range = $"'{schema.TableName}'!A1:{endColumn}";
        var response = await sheets
            .GetValuesAsync(spreadsheetId, range, cancellationToken)
            .ConfigureAwait(false);
        var raw = response.Values ?? new List<IList<object>>();
        return SheetTable.FromRawRows(schema.TableName, ConvertSerialDates(raw, schema));
    }

    // 書式なし値では日付セルがシリアル値 (数値) で届くため、DateTime 列だけ日付へ戻す。
    static List<IList<object>> ConvertSerialDates(IList<IList<object>> raw, MasterSchema schema)
    {
        var result = new List<IList<object>>(raw.Count);
        for (var r = 0; r < raw.Count; r++)
        {
            var row = raw[r];
            if (r == 0)
            {
                result.Add(row);
                continue;
            }

            var converted = new List<object>(row.Count);
            for (var c = 0; c < row.Count; c++)
            {
                var cell = row[c];
                if (
                    c < schema.Columns.Count
                    && (
                        Nullable.GetUnderlyingType(schema.Columns[c].ClrType)
                        ?? schema.Columns[c].ClrType
                    ) == typeof(DateTime)
                    && cell is double or float or int or long or decimal
                )
                {
                    cell = DateTime.FromOADate(
                        Convert.ToDouble(cell, System.Globalization.CultureInfo.InvariantCulture)
                    );
                }

                converted.Add(cell);
            }

            result.Add(converted);
        }

        return result;
    }
}
