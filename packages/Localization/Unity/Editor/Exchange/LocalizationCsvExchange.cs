using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;

namespace UnityKits.Localization.Editor
{
    public static class LocalizationCsvExchange
    {
        private const string LineEnding = "\r\n";

        public static string ExportSourceTable(TextSourceTable table)
        {
            if (table == null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            var builder = new StringBuilder();
            builder.Append(FormatRow("key", "text", "comment")).Append(LineEnding);

            for (var i = 0; i < table.Entries.Count; i++)
            {
                var entry = table.Entries[i];
                if (entry is null)
                {
                    continue;
                }

                builder.Append(FormatRow(entry.Key, entry.Text, entry.Comment)).Append(LineEnding);
            }

            return builder.ToString();
        }

        public static int ImportSourceTable(TextSourceTable table, string csv, bool clearExisting = false)
        {
            if (table == null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            var rows = ParseCsv(csv);
            if (rows.Count == 0)
            {
                return 0;
            }

            var startRow = IsHeaderRow(rows[0], "key", "text") ? 1 : 0;

            if (clearExisting)
            {
                table.Entries.Clear();
            }

            var existingByKey = new Dictionary<string, TextSourceEntry>(StringComparer.Ordinal);
            for (var i = 0; i < table.Entries.Count; i++)
            {
                var entry = table.Entries[i];
                if (entry is not null && !string.IsNullOrEmpty(entry.Key) && !existingByKey.ContainsKey(entry.Key))
                {
                    existingByKey[entry.Key] = entry;
                }
            }

            var importedCount = 0;
            for (var i = startRow; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.Length == 0 || string.IsNullOrWhiteSpace(row[0]))
                {
                    continue;
                }

                var key = row[0];
                var text = row.Length > 1 ? row[1] : string.Empty;
                var hasCommentColumn = row.Length > 2;
                var comment = hasCommentColumn ? row[2] : string.Empty;

                if (existingByKey.TryGetValue(key, out var existing))
                {
                    existing.Text = text;
                    if (hasCommentColumn)
                    {
                        existing.Comment = comment;
                    }
                }
                else
                {
                    var created = new TextSourceEntry(key, text, comment);
                    table.Entries.Add(created);
                    existingByKey[key] = created;
                }

                importedCount++;
            }

            EditorUtility.SetDirty(table);
            return importedCount;
        }

        public static string ExportTranslationTable(TextTranslationTable table)
        {
            if (table == null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            var builder = new StringBuilder();
            builder.Append(FormatRow("key", "text")).Append(LineEnding);

            for (var i = 0; i < table.Entries.Count; i++)
            {
                var entry = table.Entries[i];
                if (entry is null)
                {
                    continue;
                }

                builder.Append(FormatRow(entry.Key, entry.Text)).Append(LineEnding);
            }

            return builder.ToString();
        }

        public static int ImportTranslationTable(TextTranslationTable table, string csv, bool clearExisting = false)
        {
            if (table == null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            var rows = ParseCsv(csv);
            if (rows.Count == 0)
            {
                return 0;
            }

            var startRow = IsHeaderRow(rows[0], "key", "text") ? 1 : 0;

            if (clearExisting)
            {
                table.Entries.Clear();
            }

            var existingByKey = new Dictionary<string, TextTranslationEntry>(StringComparer.Ordinal);
            for (var i = 0; i < table.Entries.Count; i++)
            {
                var entry = table.Entries[i];
                if (entry is not null && !string.IsNullOrEmpty(entry.Key) && !existingByKey.ContainsKey(entry.Key))
                {
                    existingByKey[entry.Key] = entry;
                }
            }

            var importedCount = 0;
            for (var i = startRow; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.Length == 0 || string.IsNullOrWhiteSpace(row[0]))
                {
                    continue;
                }

                var key = row[0];
                var text = row.Length > 1 ? row[1] : string.Empty;

                if (existingByKey.TryGetValue(key, out var existing))
                {
                    existing.Text = text;
                }
                else
                {
                    var created = new TextTranslationEntry(key, text);
                    table.Entries.Add(created);
                    existingByKey[key] = created;
                }

                importedCount++;
            }

            EditorUtility.SetDirty(table);
            return importedCount;
        }

        public static string FormatRow(params string[] fields)
        {
            if (fields is null || fields.Length == 0)
            {
                return string.Empty;
            }

            var builder = new StringBuilder();
            for (var i = 0; i < fields.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                AppendEscapedField(builder, fields[i] ?? string.Empty);
            }

            return builder.ToString();
        }

        public static IReadOnlyList<string[]> ParseCsv(string? csv)
        {
            var rows = new List<string[]>();
            if (string.IsNullOrEmpty(csv))
            {
                return rows;
            }

            var index = csv[0] == '\uFEFF' ? 1 : 0;
            var length = csv.Length;
            var currentRow = new List<string>();
            var field = new StringBuilder();
            var inQuotes = false;
            var fieldStarted = false;

            while (index < length)
            {
                var c = csv[index];

                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (index + 1 < length && csv[index + 1] == '"')
                        {
                            field.Append('"');
                            index += 2;
                        }
                        else
                        {
                            inQuotes = false;
                            index++;
                        }
                    }
                    else
                    {
                        field.Append(c);
                        index++;
                    }

                    continue;
                }

                if (!fieldStarted && c == '"')
                {
                    inQuotes = true;
                    fieldStarted = true;
                    index++;
                    continue;
                }

                if (c == ',')
                {
                    currentRow.Add(field.ToString());
                    field.Clear();
                    fieldStarted = false;
                    index++;
                    continue;
                }

                if (c == '\r' || c == '\n')
                {
                    currentRow.Add(field.ToString());
                    field.Clear();
                    fieldStarted = false;

                    rows.Add(currentRow.ToArray());
                    currentRow.Clear();

                    if (c == '\r' && index + 1 < length && csv[index + 1] == '\n')
                    {
                        index += 2;
                    }
                    else
                    {
                        index++;
                    }

                    continue;
                }

                field.Append(c);
                fieldStarted = true;
                index++;
            }

            if (inQuotes)
            {
                throw new FormatException("Malformed CSV: unterminated quoted field.");
            }

            if (fieldStarted || field.Length > 0 || currentRow.Count > 0)
            {
                currentRow.Add(field.ToString());
                rows.Add(currentRow.ToArray());
            }

            return rows;
        }

        private static void AppendEscapedField(StringBuilder builder, string value)
        {
            var needsQuotes = false;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c == ',' || c == '"' || c == '\r' || c == '\n')
                {
                    needsQuotes = true;
                    break;
                }
            }

            if (!needsQuotes)
            {
                builder.Append(value);
                return;
            }

            builder.Append('"');
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c == '"')
                {
                    builder.Append("\"\"");
                }
                else
                {
                    builder.Append(c);
                }
            }

            builder.Append('"');
        }

        private static bool IsHeaderRow(string[] row, string firstColumn, string secondColumn)
        {
            return row.Length >= 2
                && string.Equals(row[0].Trim(), firstColumn, StringComparison.OrdinalIgnoreCase)
                && string.Equals(row[1].Trim(), secondColumn, StringComparison.OrdinalIgnoreCase);
        }
    }
}
