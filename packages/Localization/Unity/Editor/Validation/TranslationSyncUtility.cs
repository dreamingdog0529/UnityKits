using System;
using System.Collections.Generic;
using UnityEditor;

namespace UnityKits.Localization.Editor
{
    public readonly struct TranslationSyncResult
    {
        public TranslationSyncResult(int addedCount, int removedCount, int preservedCount)
        {
            AddedCount = addedCount;
            RemovedCount = removedCount;
            PreservedCount = preservedCount;
        }

        public int AddedCount { get; }

        public int RemovedCount { get; }

        public int PreservedCount { get; }

        public bool HasChanges => AddedCount > 0 || RemovedCount > 0;
    }

    public static class TranslationSyncUtility
    {
        public static TranslationSyncResult Sync(
            TextSourceTable sourceTable,
            TextTranslationTable translationTable,
            bool removeExtraKeys = false
        )
        {
            if (sourceTable == null)
            {
                throw new ArgumentNullException(nameof(sourceTable));
            }

            if (translationTable == null)
            {
                throw new ArgumentNullException(nameof(translationTable));
            }

            var sourceKeys = new HashSet<string>(StringComparer.Ordinal);
            var orderedSourceKeys = new List<string>(sourceTable.Entries.Count);

            for (var i = 0; i < sourceTable.Entries.Count; i++)
            {
                var entry = sourceTable.Entries[i];
                if (entry is null || string.IsNullOrWhiteSpace(entry.Key))
                {
                    continue;
                }

                if (sourceKeys.Add(entry.Key))
                {
                    orderedSourceKeys.Add(entry.Key);
                }
            }

            var existingKeys = new HashSet<string>(StringComparer.Ordinal);
            var preservedCount = 0;
            var removedCount = 0;

            for (var i = translationTable.Entries.Count - 1; i >= 0; i--)
            {
                var entry = translationTable.Entries[i];
                if (entry is null)
                {
                    continue;
                }

                if (removeExtraKeys && !sourceKeys.Contains(entry.Key))
                {
                    translationTable.Entries.RemoveAt(i);
                    removedCount++;
                }
                else
                {
                    existingKeys.Add(entry.Key);
                    preservedCount++;
                }
            }

            var addedCount = 0;
            for (var i = 0; i < orderedSourceKeys.Count; i++)
            {
                var key = orderedSourceKeys[i];
                if (!existingKeys.Contains(key))
                {
                    translationTable.Entries.Add(new TextTranslationEntry(key, string.Empty));
                    existingKeys.Add(key);
                    addedCount++;
                }
            }

            var linkedSource = false;
            if (translationTable.SourceTable == null)
            {
                translationTable.SourceTable = sourceTable;
                linkedSource = true;
            }

            var result = new TranslationSyncResult(addedCount, removedCount, preservedCount);
            if (result.HasChanges || linkedSource)
            {
                EditorUtility.SetDirty(translationTable);
            }

            return result;
        }
    }
}
