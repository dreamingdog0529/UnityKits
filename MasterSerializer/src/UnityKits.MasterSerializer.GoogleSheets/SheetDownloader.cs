using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.GoogleSheets;

internal static class SheetDownloader
{
    public static async Task<TableData> DownloadTableAsync(ISheetsService sheets, string spreadsheetId, MasterSchema schema, CancellationToken cancellationToken)
    {
        var endColumn = SheetFormulaBuilder.ToColumnLetters(schema.Columns.Count - 1);
        var range = $"'{schema.TableName}'!A1:{endColumn}";
        var response = await sheets.GetValuesAsync(spreadsheetId, range, cancellationToken).ConfigureAwait(false);
        var raw = response.Values ?? new List<IList<object>>();
        return TableData.FromRawRows(schema.TableName, ConvertSerialDates(raw, schema));
    }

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
                if (c < schema.Columns.Count && schema.Columns[c].ValueType == MasterValueType.DateTime && cell is double or float or int or long or decimal)
                {
                    cell = DateTime.FromOADate(Convert.ToDouble(cell, CultureInfo.InvariantCulture));
                }

                converted.Add(cell);
            }

            result.Add(converted);
        }

        return result;
    }
}
