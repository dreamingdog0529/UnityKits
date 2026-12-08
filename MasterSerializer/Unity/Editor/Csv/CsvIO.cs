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
    static CsvConfiguration CreateReadConfiguration() =>
        new(CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = false,
            IgnoreBlankLines = false,
            MissingFieldFound = null,
            BadDataFound = null,
        };

    static CsvConfiguration CreateWriteConfiguration(string newLine) =>
        new(CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = false,
            MissingFieldFound = null,
            BadDataFound = null,
            NewLine = newLine,
        };

    public static TableData ReadFile(string path, string tableName, Encoding encoding)
    {
        if (!File.Exists(path))
        {
            return new TableData(tableName, Array.Empty<string>(), Array.Empty<TableRow>());
        }

        using var streamReader = new StreamReader(path, encoding, detectEncodingFromByteOrderMarks: true);
        return ParseReader(tableName, streamReader);
    }

    public static TableData ParseText(string tableName, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new TableData(tableName, Array.Empty<string>(), Array.Empty<TableRow>());
        }

        using var stringReader = new StringReader(text);
        return ParseReader(tableName, stringReader);
    }

    public static void WriteTable(string path, TableData table, Encoding encoding, string newLine)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var streamWriter = new StreamWriter(path, append: false, encoding);
        using var writer = new CsvWriter(streamWriter, CreateWriteConfiguration(newLine));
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

    public static void WriteHeaderOnly(
        string path,
        string tableName,
        IReadOnlyList<string> headers,
        Encoding encoding,
        string newLine
    ) => WriteTable(path, new TableData(tableName, headers, Array.Empty<TableRow>()), encoding, newLine);

    static TableData ParseReader(string tableName, TextReader textReader)
    {
        using var reader = new CsvReader(textReader, CreateReadConfiguration());
        string[]? headers = null;
        var rows = new List<TableRow>();

        while (reader.Read())
        {
            var record = reader.Parser.Record;
            if (record == null || record.Length == 0)
            {
                continue;
            }

            if (headers == null)
            {
                if (IsCompletelyEmptyLine(record))
                {
                    continue;
                }

                headers = record;
                continue;
            }

            if (IsCompletelyEmptyLine(record))
            {
                continue;
            }

            if (headers.Length >= 2 && record.Length == 1 && string.IsNullOrWhiteSpace(record[0]))
            {
                continue;
            }

            var cells = new CellValue[headers.Length];
            var allBlank = true;
            for (var c = 0; c < headers.Length; c++)
            {
                var cell = c < record.Length ? new CellValue(record[c]) : default;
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

            rows.Add(new TableRow(reader.Parser.Row, cells));
        }

        if (headers == null)
        {
            return new TableData(tableName, Array.Empty<string>(), Array.Empty<TableRow>());
        }

        return new TableData(tableName, headers, rows);
    }

    static bool IsCompletelyEmptyLine(string[] record) => record.Length == 1 && record[0].Length == 0;
}
