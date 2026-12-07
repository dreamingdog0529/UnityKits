using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;

namespace UnityKits.MasterSerializer.Csv;

internal static class CsvIO
{
    const int HeaderRowOffset = 1;

    static CsvConfiguration CreateConfiguration(string newLine) =>
        new(CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = false,
            MissingFieldFound = null,
            BadDataFound = null,
            NewLine = newLine,
        };

    public static TableData ReadFile(string path, string tableName, Encoding encoding, string newLine)
    {
        if (!File.Exists(path))
        {
            return new TableData(tableName, Array.Empty<string>(), Array.Empty<TableRow>());
        }

        return ParseText(tableName, File.ReadAllText(path, encoding), newLine);
    }

    public static TableData ParseText(string tableName, string text, string? newLine = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new TableData(tableName, Array.Empty<string>(), Array.Empty<TableRow>());
        }

        var records = ParseRecords(text, newLine ?? Environment.NewLine);
        if (records.Count == 0)
        {
            return new TableData(tableName, Array.Empty<string>(), Array.Empty<TableRow>());
        }

        var headers = records[0];
        var rows = new List<TableRow>(Math.Max(0, records.Count - HeaderRowOffset));
        for (var r = HeaderRowOffset; r < records.Count; r++)
        {
            var raw = records[r];
            var cells = new CellValue[headers.Length];
            var allBlank = true;
            for (var c = 0; c < headers.Length; c++)
            {
                var cell = c < raw.Length ? new CellValue(raw[c]) : default;
                cells[c] = cell;
                if (!cell.IsBlank)
                {
                    allBlank = false;
                }
            }

            if (allBlank)
            {
                continue;
            }

            rows.Add(new TableRow(r + HeaderRowOffset, cells));
        }

        return new TableData(tableName, headers, rows);
    }

    public static void WriteTable(string path, TableData table, Encoding encoding, string newLine)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var stringWriter = new StringWriter(CultureInfo.InvariantCulture);
        using (var writer = new CsvWriter(stringWriter, CreateConfiguration(newLine)))
        {
            for (var i = 0; i < table.Headers.Count; i++)
            {
                writer.WriteField(table.Headers[i]);
            }

            writer.NextRecord();
            for (var r = 0; r < table.Rows.Count; r++)
            {
                var row = table.Rows[r];
                for (var c = 0; c < table.Headers.Count; c++)
                {
                    writer.WriteField(row[c].RawText);
                }

                writer.NextRecord();
            }
        }

        File.WriteAllText(path, stringWriter.ToString(), encoding);
    }

    public static void WriteHeaderOnly(
        string path,
        string tableName,
        IReadOnlyList<string> headers,
        Encoding encoding,
        string newLine
    ) => WriteTable(path, new TableData(tableName, headers, Array.Empty<TableRow>()), encoding, newLine);

    static List<string[]> ParseRecords(string text, string newLine)
    {
        var records = new List<string[]>();
        using var stringReader = new StringReader(text);
        using var reader = new CsvReader(stringReader, CreateConfiguration(newLine));
        while (reader.Read())
        {
            var record = reader.Parser.Record;
            if (record == null)
            {
                continue;
            }

            if (record.Length == 1 && string.IsNullOrWhiteSpace(record[0]))
            {
                continue;
            }

            records.Add(record);
        }

        return records;
    }
}
