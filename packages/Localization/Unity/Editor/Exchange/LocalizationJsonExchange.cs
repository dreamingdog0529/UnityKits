using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace UnityKits.Localization.Editor
{
    public static class LocalizationJsonExchange
    {
        [Serializable]
        private sealed class SourceEntryRecord
        {
            public string Key = string.Empty;
            public string Text = string.Empty;
            public string Comment = string.Empty;
        }

        [Serializable]
        private sealed class SourceTableDocument
        {
            public string TableId = string.Empty;
            public string SourceLocale = string.Empty;
            public List<SourceEntryRecord> Entries = new();
        }

        [Serializable]
        private sealed class TranslationEntryRecord
        {
            public string Key = string.Empty;
            public string Text = string.Empty;
        }

        [Serializable]
        private sealed class TranslationTableDocument
        {
            public string TableId = string.Empty;
            public string LocaleCode = string.Empty;
            public List<TranslationEntryRecord> Entries = new();
        }

        public static string ExportSourceTable(TextSourceTable table, bool prettyPrint = true)
        {
            if (table == null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            var document = new SourceTableDocument
            {
                TableId = table.ResolvedTableId,
                SourceLocale = table.SourceLocale,
                Entries = new List<SourceEntryRecord>(table.Entries.Count),
            };

            for (var i = 0; i < table.Entries.Count; i++)
            {
                var entry = table.Entries[i];
                if (entry is null)
                {
                    continue;
                }

                document.Entries.Add(
                    new SourceEntryRecord
                    {
                        Key = entry.Key,
                        Text = entry.Text,
                        Comment = entry.Comment,
                    }
                );
            }

            return JsonUtility.ToJson(document, prettyPrint);
        }

        public static int ImportSourceTable(TextSourceTable table, string json, bool clearExisting = false)
        {
            if (table == null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                return 0;
            }

            var document = JsonUtility.FromJson<SourceTableDocument>(json);
            if (document is null)
            {
                return 0;
            }

            if (clearExisting)
            {
                table.Entries.Clear();
                if (!string.IsNullOrWhiteSpace(document.TableId))
                {
                    table.TableId = document.TableId;
                }

                if (!string.IsNullOrWhiteSpace(document.SourceLocale))
                {
                    table.SourceLocale = document.SourceLocale;
                }
            }
            else
            {
                if (string.IsNullOrWhiteSpace(table.TableId) && !string.IsNullOrWhiteSpace(document.TableId))
                {
                    table.TableId = document.TableId;
                }

                if (string.IsNullOrWhiteSpace(table.SourceLocale) && !string.IsNullOrWhiteSpace(document.SourceLocale))
                {
                    table.SourceLocale = document.SourceLocale;
                }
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
            if (document.Entries is not null)
            {
                for (var i = 0; i < document.Entries.Count; i++)
                {
                    var record = document.Entries[i];
                    if (record is null || string.IsNullOrWhiteSpace(record.Key))
                    {
                        continue;
                    }

                    if (existingByKey.TryGetValue(record.Key, out var existing))
                    {
                        existing.Text = record.Text ?? string.Empty;
                        existing.Comment = record.Comment ?? string.Empty;
                    }
                    else
                    {
                        var created = new TextSourceEntry(
                            record.Key,
                            record.Text ?? string.Empty,
                            record.Comment ?? string.Empty
                        );
                        table.Entries.Add(created);
                        existingByKey[record.Key] = created;
                    }

                    importedCount++;
                }
            }

            EditorUtility.SetDirty(table);
            return importedCount;
        }

        public static string ExportTranslationTable(TextTranslationTable table, bool prettyPrint = true)
        {
            if (table == null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            var document = new TranslationTableDocument
            {
                TableId = table.ResolvedTableId,
                LocaleCode = table.LocaleCode,
                Entries = new List<TranslationEntryRecord>(table.Entries.Count),
            };

            for (var i = 0; i < table.Entries.Count; i++)
            {
                var entry = table.Entries[i];
                if (entry is null)
                {
                    continue;
                }

                document.Entries.Add(new TranslationEntryRecord { Key = entry.Key, Text = entry.Text });
            }

            return JsonUtility.ToJson(document, prettyPrint);
        }

        public static int ImportTranslationTable(TextTranslationTable table, string json, bool clearExisting = false)
        {
            if (table == null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                return 0;
            }

            var document = JsonUtility.FromJson<TranslationTableDocument>(json);
            if (document is null)
            {
                return 0;
            }

            if (clearExisting)
            {
                table.Entries.Clear();
                if (!string.IsNullOrWhiteSpace(document.TableId))
                {
                    table.TableId = document.TableId;
                }

                if (!string.IsNullOrWhiteSpace(document.LocaleCode))
                {
                    table.LocaleCode = document.LocaleCode;
                }
            }
            else
            {
                if (string.IsNullOrWhiteSpace(table.TableId) && !string.IsNullOrWhiteSpace(document.TableId))
                {
                    table.TableId = document.TableId;
                }

                if (string.IsNullOrWhiteSpace(table.LocaleCode) && !string.IsNullOrWhiteSpace(document.LocaleCode))
                {
                    table.LocaleCode = document.LocaleCode;
                }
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
            if (document.Entries is not null)
            {
                for (var i = 0; i < document.Entries.Count; i++)
                {
                    var record = document.Entries[i];
                    if (record is null || string.IsNullOrWhiteSpace(record.Key))
                    {
                        continue;
                    }

                    if (existingByKey.TryGetValue(record.Key, out var existing))
                    {
                        existing.Text = record.Text ?? string.Empty;
                    }
                    else
                    {
                        var created = new TextTranslationEntry(record.Key, record.Text ?? string.Empty);
                        table.Entries.Add(created);
                        existingByKey[record.Key] = created;
                    }

                    importedCount++;
                }
            }

            EditorUtility.SetDirty(table);
            return importedCount;
        }
    }
}
