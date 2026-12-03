using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using UnityKits.MasterSheet.Core;

namespace UnityKits.MasterSheet.Csv;

public static class CsvIO
{
    private static readonly char[] _anyOf = new[] { ',', '"', '\r', '\n' };

    static CsvConfiguration CreateConfiguration() =>
        new(CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = false,
            MissingFieldFound = null,
            BadDataFound = null,
            NewLine = Environment.NewLine,
        };

    public static SheetTable ReadFile(string path, string sheetName)
    {
        if (!File.Exists(path))
        {
            return new SheetTable(sheetName, Array.Empty<string>(), Array.Empty<SheetRow>());
        }

        return ParseText(sheetName, File.ReadAllText(path, Encoding.UTF8));
    }

    public static SheetTable ParseLines(string sheetName, IReadOnlyList<string> lines)
    {
        if (lines == null || lines.Count == 0)
        {
            return new SheetTable(sheetName, Array.Empty<string>(), Array.Empty<SheetRow>());
        }

        return ParseText(sheetName, string.Join("\n", lines));
    }

    public static SheetTable ParseText(string sheetName, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new SheetTable(sheetName, Array.Empty<string>(), Array.Empty<SheetRow>());
        }

        var rawRows = new List<IList<object>>();
        foreach (var record in ParseRecords(text))
        {
            if (record.Count == 1 && string.IsNullOrWhiteSpace(record[0]))
            {
                continue;
            }

            rawRows.Add(record.Cast<object>().ToList());
        }

        return SheetTable.FromRawRows(sheetName, rawRows);
    }

    public static void WriteTable(string path, SheetTable table)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var stringWriter = new StringWriter(CultureInfo.InvariantCulture);
        using (var writer = new CsvWriter(stringWriter, CreateConfiguration()))
        {
            foreach (var header in table.Headers)
            {
                writer.WriteField(header);
            }

            writer.NextRecord();
            foreach (var row in table.Rows)
            {
                for (var i = 0; i < table.Headers.Count; i++)
                {
                    writer.WriteField(row[i].Text ?? string.Empty);
                }

                writer.NextRecord();
            }
        }

        File.WriteAllText(path, stringWriter.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public static void WriteHeaderOnly(string path, IReadOnlyList<string> headers)
    {
        WriteTable(path, new SheetTable(Path.GetFileNameWithoutExtension(path), headers, Array.Empty<SheetRow>()));
    }

    public static IReadOnlyList<string> ParseLine(string line)
    {
        var records = ParseRecords(line ?? string.Empty);
        return records.Count > 0 ? records[0] : new List<string> { string.Empty };
    }

    static List<List<string>> ParseRecords(string text)
    {
        var records = new List<List<string>>();
        using var stringReader = new StringReader(text);
        using var reader = new CsvReader(stringReader, CreateConfiguration());
        while (reader.Read())
        {
            var record = reader.Parser.Record;
            if (record != null)
            {
                records.Add(new List<string>(record));
            }
        }

        return records;
    }

    public static string Escape(string value)
    {
        if (value.IndexOfAny(_anyOf) < 0)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
