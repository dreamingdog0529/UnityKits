using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.SaveData.Editor
{
    public static class ViewerDisplayNames
    {
        public const string SavedFilesLabel = "Saved files";
        public const string DefaultRootLabel = "This game's save folder";
        public const string ChooseFolderLabel = "Choose folder...";
        public const string ApplyLabel = "Apply";
        public const string RevertLabel = "Revert";
        public const string FieldsTabLabel = "Fields";
        public const string JsonTabLabel = "JSON";

        public const string JsonOnlyHint = "Edit via the JSON view";

        public const string EmptyCollectionLabel = "This collection has no entries.";

        public const string AddEntryLabel = "Add entry";

        public const string RemoveEntryLabel = "Remove";

        public const string DuplicateKeyWarning = "Duplicate key — each entry needs a unique key.";

        public const string NoDocumentSelectedTitle = "No document selected";

        public const string NoDocumentSelectedHint = "Pick one from the list to view and edit its saved values.";

        public const string OpenFileLabel = "Open file";

        public static string RevealLabel(RuntimePlatform platform)
        {
            switch (platform)
            {
                case RuntimePlatform.OSXEditor:
                    return "Reveal in Finder";
                case RuntimePlatform.LinuxEditor:
                    return "Show in file manager";
                default:
                    return "Show in Explorer";
            }
        }

        public static string StateLabel(DocumentState state)
        {
            switch (state)
            {
                case DocumentState.Editable:
                    return "Editable";
                case DocumentState.ReadOnlyRoundTrip:
                    return "View only";
                case DocumentState.ReadOnlyFormatVersion:
                    return "View only (old format)";
                case DocumentState.UnknownKey:
                    return "Unknown data";
                case DocumentState.Unreadable:
                    return "Can't read";
                default:
                    return "Unknown";
            }
        }

        public static string StateDescription(DocumentState state)
        {
            switch (state)
            {
                case DocumentState.Editable:
                    return string.Empty;
                case DocumentState.ReadOnlyRoundTrip:
                    return "This value can't be edited safely in the viewer.";
                case DocumentState.ReadOnlyFormatVersion:
                    return "Open the game once so it can upgrade this save.";
                case DocumentState.UnknownKey:
                    return "Not part of the selected save type; kept as-is when you save.";
                case DocumentState.Unreadable:
                    return "Encrypted, scrambled, or damaged.";
                default:
                    return string.Empty;
            }
        }

        public static string ShortTypeName(Type type)
        {
            if (type is null)
                throw new ArgumentNullException(nameof(type));
            return type.Name;
        }

        public static string DocumentDisplayName(string storageKey, string? propertyName, string? typeName)
        {
            if (!string.IsNullOrEmpty(propertyName))
                return propertyName!;
            if (!string.IsNullOrEmpty(typeName))
                return typeName!;
            return storageKey ?? string.Empty;
        }

        public static string FormatDocumentLine(DocumentEntry entry, bool includeTechnicalDetails)
        {
            if (entry is null)
                throw new ArgumentNullException(nameof(entry));

            string name = DocumentDisplayName(
                entry.StorageKey,
                entry.Descriptor?.PropertyName,
                entry.Descriptor?.DocumentType.Name
            );
            string state = StateLabel(entry.State);
            if (!includeTechnicalDetails)
                return $"{name}  ·  {state}";

            string typeName = entry.Descriptor?.DocumentType.Name ?? "?";
            return $"{name}  ·  {state}  ·  {typeName}  ·  {entry.StorageKey}  ·  {entry.SizeBytes} B";
        }

        public static List<string> DisambiguatedNames(IReadOnlyList<string> rawNames)
        {
            if (rawNames is null)
                throw new ArgumentNullException(nameof(rawNames));

            Dictionary<string, int> totals = new Dictionary<string, int>(StringComparer.Ordinal);
            HashSet<string> reserved = new HashSet<string>(StringComparer.Ordinal);
            foreach (string name in rawNames)
            {
                string safeName = name ?? string.Empty;
                totals[safeName] = totals.TryGetValue(safeName, out int count) ? count + 1 : 1;
                reserved.Add(safeName);
            }

            List<string> labels = new List<string>(rawNames.Count);
            Dictionary<string, int> nextNumber = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string name in rawNames)
            {
                string safeName = name ?? string.Empty;
                if (totals[safeName] == 1)
                {
                    labels.Add(safeName);
                    continue;
                }

                int suffix = nextNumber.TryGetValue(safeName, out int current) ? current : 1;
                string candidate = $"{safeName} ({suffix})";
                while (!reserved.Add(candidate))
                {
                    suffix++;
                    candidate = $"{safeName} ({suffix})";
                }

                nextNumber[safeName] = suffix + 1;
                labels.Add(candidate);
            }

            return labels;
        }

        public static List<string> DisambiguatedShortNames(IReadOnlyList<Type> types)
        {
            if (types is null)
                throw new ArgumentNullException(nameof(types));

            List<string> rawNames = new List<string>(types.Count);
            foreach (Type type in types)
                rawNames.Add(ShortTypeName(type));

            return DisambiguatedNames(rawNames);
        }

        public static bool TryCreateDefaultJson(Type entityType, out string json, out string? error)
        {
            if (entityType is null)
                throw new ArgumentNullException(nameof(entityType));

            object? instance;
            try
            {
                instance = Activator.CreateInstance(entityType);
            }
            catch (Exception ex)
            {
                json = string.Empty;
                error = $"Cannot create a default {ShortTypeName(entityType)}: {ex.Message}";
                return false;
            }

            if (instance is null)
            {
                json = string.Empty;
                error = $"Cannot create a default {ShortTypeName(entityType)}.";
                return false;
            }

            try
            {
                json = MemoryPackJsonConverter.ToJson(instance, entityType);
                _ = MemoryPackJsonConverter.ObjectFromJson(json, entityType);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                json = string.Empty;
                error = $"Cannot prepare a default {ShortTypeName(entityType)}: {ex.Message}";
                return false;
            }
        }
    }
}
