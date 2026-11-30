using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MasterSheet.Core;

namespace MasterSheet.Csv;

public static class CsvIO
{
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

        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", table.Headers.Select(Escape)));
        foreach (var row in table.Rows)
        {
            var cells = new string[table.Headers.Count];
            for (var i = 0; i < table.Headers.Count; i++)
            {
                cells[i] = Escape(row[i].Text ?? string.Empty);
            }

            sb.AppendLine(string.Join(",", cells));
        }

        File.WriteAllText(
            path,
            sb.ToString(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
        );
    }

    public static void WriteHeaderOnly(string path, IReadOnlyList<string> headers)
    {
        WriteTable(
            path,
            new SheetTable(Path.GetFileNameWithoutExtension(path), headers, Array.Empty<SheetRow>())
        );
    }

    public static IReadOnlyList<string> ParseLine(string line)
    {
        var records = ParseRecords(line ?? string.Empty);
        return records.Count > 0 ? records[0] : new List<string> { string.Empty };
    }

    // 引用フィールド内の改行はレコードの区切りではないため、物理行ではなく文字単位で読む。
    static List<List<string>> ParseRecords(string text)
    {
        var records = new List<List<string>>();
        var fields = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        var recordHasContent = false;

        void EndRecord()
        {
            fields.Add(sb.ToString());
            sb.Clear();
            records.Add(new List<string>(fields));
            fields.Clear();
            recordHasContent = false;
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                recordHasContent = true;
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        sb.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            else if (c == '"')
            {
                recordHasContent = true;
                inQuotes = true;
            }
            else if (c == ',')
            {
                recordHasContent = true;
                fields.Add(sb.ToString());
                sb.Clear();
            }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                EndRecord();
            }
            else
            {
                recordHasContent = true;
                sb.Append(c);
            }
        }

        if (recordHasContent || fields.Count > 0 || sb.Length > 0)
        {
            EndRecord();
        }

        return records;
    }

    public static string Escape(string value)
    {
        if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
