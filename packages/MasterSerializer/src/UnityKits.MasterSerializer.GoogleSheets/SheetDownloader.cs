using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.GoogleSheets;

internal static class SheetDownloader
{
    const double MinOADateExclusive = -657435.0;
    const double MaxOADateExclusive = 2958466.0;

    public static async Task<TableData> DownloadTableAsync(
        ISheetsService sheets,
        string spreadsheetId,
        MasterSchema schema,
        CancellationToken cancellationToken
    )
    {
        var range = SheetFormulaBuilder.QuoteSheetTitle(schema.TableName);
        var response = await sheets.GetValuesAsync(spreadsheetId, range, cancellationToken).ConfigureAwait(false);
        var raw = response.Values ?? new List<IList<object>>();
        return TableData.FromRawRows(schema.TableName, ConvertSerialDates(raw, schema));
    }

    internal static IList<IList<object>> ConvertSerialDates(IList<IList<object>> raw, MasterSchema schema)
    {
        if (raw.Count <= 1)
        {
            return raw;
        }

        var headerRow = raw[0];
        var indexByHeader = new Dictionary<string, int>(headerRow.Count, StringComparer.Ordinal);
        for (var i = 0; i < headerRow.Count; i++)
        {
            var header = headerRow[i]?.ToString() ?? string.Empty;
            if (!indexByHeader.ContainsKey(header))
            {
                indexByHeader[header] = i;
            }
        }

        HashSet<int>? dateColumns = null;
        for (var i = 0; i < schema.Columns.Count; i++)
        {
            var column = schema.Columns[i];
            if (column.ValueType == MasterValueType.DateTime && indexByHeader.TryGetValue(column.Name, out var idx))
            {
                dateColumns ??= new HashSet<int>();
                dateColumns.Add(idx);
            }
        }

        if (dateColumns == null)
        {
            return raw;
        }

        var result = new List<IList<object>>(raw.Count) { headerRow };
        for (var r = 1; r < raw.Count; r++)
        {
            var row = raw[r];
            var converted = new List<object>(row.Count);
            for (var c = 0; c < row.Count; c++)
            {
                var cell = row[c];
                if (dateColumns.Contains(c) && cell is double or float or int or long or decimal)
                {
                    var serial = Convert.ToDouble(cell, CultureInfo.InvariantCulture);
                    if (serial > MinOADateExclusive && serial < MaxOADateExclusive)
                    {
                        cell = DateTime.FromOADate(serial);
                    }
                }

                converted.Add(cell);
            }

            result.Add(converted);
        }

        return result;
    }
}
