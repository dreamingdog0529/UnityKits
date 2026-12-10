using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Localization.Editor
{
    [CustomEditor(typeof(TextTranslationTable))]
    public sealed class TextTranslationTableEditor : UnityEditor.Editor
    {
        private string _searchQuery = string.Empty;
        private bool _untranslatedOnly;
        private bool _removeExtraKeysOnSync;
        private VisualElement? _entriesContainer;
        private HelpBox? _statusBox;

        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            var table = target as TextTranslationTable;
            if (table == null)
            {
                return root;
            }

            var headerSection = new VisualElement();
            headerSection.style.marginBottom = 8;
            headerSection.Add(new PropertyField(serializedObject.FindProperty("_tableId")));

            var sourceField = new PropertyField(serializedObject.FindProperty("_sourceTable"));
            sourceField.RegisterValueChangeCallback(_ => RebuildEntries(table));
            headerSection.Add(sourceField);

            headerSection.Add(new PropertyField(serializedObject.FindProperty("_localeCode")));
            root.Add(headerSection);

            var syncRow = new VisualElement();
            syncRow.style.flexDirection = FlexDirection.Row;
            syncRow.style.alignItems = Align.Center;
            syncRow.style.marginBottom = 6;

            var syncButton = new Button(() => SyncFromSource(table)) { text = "Sync From Source" };
            syncButton.style.flexGrow = 1;
            syncRow.Add(syncButton);

            var removeExtraToggle = new Toggle("Remove Extra") { value = _removeExtraKeysOnSync };
            removeExtraToggle.RegisterValueChangedCallback(evt => _removeExtraKeysOnSync = evt.newValue);
            syncRow.Add(removeExtraToggle);
            root.Add(syncRow);

            _statusBox = new HelpBox(string.Empty, HelpBoxMessageType.Info);
            _statusBox.style.display = DisplayStyle.None;
            _statusBox.style.marginBottom = 6;
            root.Add(_statusBox);

            var searchField = new TextField("Search") { value = _searchQuery };
            searchField.RegisterValueChangedCallback(evt =>
            {
                _searchQuery = evt.newValue ?? string.Empty;
                RebuildEntries(table);
            });
            root.Add(searchField);

            var untranslatedToggle = new Toggle("Untranslated Only") { value = _untranslatedOnly };
            untranslatedToggle.style.marginBottom = 8;
            untranslatedToggle.RegisterValueChangedCallback(evt =>
            {
                _untranslatedOnly = evt.newValue;
                RebuildEntries(table);
            });
            root.Add(untranslatedToggle);

            _entriesContainer = new VisualElement();
            root.Add(_entriesContainer);

            RebuildEntries(table);
            return root;
        }

        private void SyncFromSource(TextTranslationTable table)
        {
            if (table.SourceTable == null)
            {
                SetStatus("Assign a SourceTable before syncing.", HelpBoxMessageType.Warning);
                return;
            }

            Undo.RecordObject(table, "Sync Translation Table From Source");
            var result = TranslationSyncUtility.Sync(table.SourceTable, table, _removeExtraKeysOnSync);
            SetStatus(
                $"Sync completed: +{result.AddedCount} added, -{result.RemovedCount} removed, {result.PreservedCount} preserved.",
                HelpBoxMessageType.Info
            );
            RebuildEntries(table);
        }

        private void RebuildEntries(TextTranslationTable table)
        {
            if (_entriesContainer is null)
            {
                return;
            }

            _entriesContainer.Clear();

            var sourceMap = BuildSourceMap(table.SourceTable);
            var untranslatedCount = 0;
            for (var i = 0; i < table.Entries.Count; i++)
            {
                var entry = table.Entries[i];
                if (entry is not null && string.IsNullOrWhiteSpace(entry.Text))
                {
                    untranslatedCount++;
                }
            }

            var summaryLabel = new Label($"Entries ({table.Entries.Count}) — Untranslated: {untranslatedCount}");
            summaryLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            summaryLabel.style.marginBottom = 4;
            _entriesContainer.Add(summaryLabel);

            for (var i = 0; i < table.Entries.Count; i++)
            {
                var entry = table.Entries[i];
                if (entry is null)
                {
                    continue;
                }

                var isUntranslated = string.IsNullOrWhiteSpace(entry.Text);
                if (_untranslatedOnly && !isUntranslated)
                {
                    continue;
                }

                sourceMap.TryGetValue(entry.Key, out var sourceEntry);
                if (!MatchesFilter(entry, sourceEntry, _searchQuery))
                {
                    continue;
                }

                _entriesContainer.Add(CreateEntryCard(table, entry, sourceEntry, i));
            }
        }

        private VisualElement CreateEntryCard(
            TextTranslationTable table,
            TextTranslationEntry entry,
            TextSourceEntry? sourceEntry,
            int index
        )
        {
            var card = new VisualElement();
            card.style.borderTopWidth = 1;
            card.style.borderBottomWidth = 1;
            card.style.borderLeftWidth = 3;
            card.style.borderRightWidth = 1;
            var defaultBorder = new Color(0.3f, 0.3f, 0.3f, 0.8f);
            card.style.borderTopColor = defaultBorder;
            card.style.borderBottomColor = defaultBorder;
            card.style.borderRightColor = defaultBorder;
            card.style.paddingTop = 4;
            card.style.paddingBottom = 4;
            card.style.paddingLeft = 6;
            card.style.paddingRight = 6;
            card.style.marginBottom = 6;

            var topRow = new VisualElement();
            topRow.style.flexDirection = FlexDirection.Row;

            var keyField = new TextField("Key") { value = entry.Key };
            keyField.style.flexGrow = 1;
            keyField.RegisterValueChangedCallback(evt =>
            {
                Undo.RecordObject(table, "Edit Translation Key");
                entry.Key = evt.newValue ?? string.Empty;
                EditorUtility.SetDirty(table);
            });
            topRow.Add(keyField);

            var badge = new Label("UNTRANSLATED");
            badge.style.color = new Color(0.95f, 0.72f, 0.2f, 1f);
            badge.style.unityFontStyleAndWeight = FontStyle.Bold;
            badge.style.marginLeft = 4;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            topRow.Add(badge);

            var removeButton = new Button(() =>
            {
                Undo.RecordObject(table, "Remove Translation Entry");
                if (index >= 0 && index < table.Entries.Count)
                {
                    table.Entries.RemoveAt(index);
                    EditorUtility.SetDirty(table);
                    RebuildEntries(table);
                }
            })
            {
                text = "X",
            };
            removeButton.style.width = 24;
            topRow.Add(removeButton);
            card.Add(topRow);

            var sourceLabel = new Label(
                sourceEntry is not null ? $"Source: {sourceEntry.Text}" : "Source: (not found in SourceTable)"
            );
            sourceLabel.style.whiteSpace = WhiteSpace.Normal;
            sourceLabel.style.color = sourceEntry is not null
                ? new Color(0.7f, 0.7f, 0.7f, 1f)
                : new Color(0.95f, 0.65f, 0.25f, 1f);
            sourceLabel.style.marginTop = 2;
            sourceLabel.style.marginBottom = 2;
            card.Add(sourceLabel);

            var textField = new TextField("Translation") { value = entry.Text, multiline = true };
            var validationBox = new HelpBox(string.Empty, HelpBoxMessageType.Error);

            void UpdateValidation(string text)
            {
                var isEmpty = string.IsNullOrWhiteSpace(text);
                badge.style.display = isEmpty ? DisplayStyle.Flex : DisplayStyle.None;

                if (isEmpty)
                {
                    validationBox.style.display = DisplayStyle.None;
                    card.style.borderLeftColor = new Color(0.95f, 0.72f, 0.2f, 1f);
                    return;
                }

                var parseResult = IcuPlaceholderExtractor.Parse(text);
                if (!parseResult.IsValid)
                {
                    validationBox.text = $"ICU Syntax Error: {parseResult.ErrorMessage}";
                    validationBox.messageType = HelpBoxMessageType.Error;
                    validationBox.style.display = DisplayStyle.Flex;
                    card.style.borderLeftColor = new Color(0.9f, 0.25f, 0.25f, 1f);
                    return;
                }

                if (sourceEntry is not null)
                {
                    var sourceParse = IcuPlaceholderExtractor.Parse(sourceEntry.Text);
                    if (sourceParse.IsValid)
                    {
                        var sourceSet = new HashSet<string>(sourceParse.Placeholders, StringComparer.Ordinal);
                        var transSet = new HashSet<string>(parseResult.Placeholders, StringComparer.Ordinal);
                        if (!sourceSet.SetEquals(transSet))
                        {
                            validationBox.text =
                                $"Placeholder mismatch. Source: [{string.Join(", ", sourceParse.Placeholders)}], Translation: [{string.Join(", ", parseResult.Placeholders)}]";
                            validationBox.messageType = HelpBoxMessageType.Error;
                            validationBox.style.display = DisplayStyle.Flex;
                            card.style.borderLeftColor = new Color(0.9f, 0.25f, 0.25f, 1f);
                            return;
                        }
                    }
                }

                validationBox.style.display = DisplayStyle.None;
                card.style.borderLeftColor = new Color(0.3f, 0.75f, 0.45f, 1f);
            }

            textField.RegisterValueChangedCallback(evt =>
            {
                Undo.RecordObject(table, "Edit Translation Text");
                entry.Text = evt.newValue ?? string.Empty;
                EditorUtility.SetDirty(table);
                UpdateValidation(entry.Text);
            });
            card.Add(textField);
            card.Add(validationBox);

            UpdateValidation(entry.Text);
            return card;
        }

        private void SetStatus(string message, HelpBoxMessageType messageType)
        {
            if (_statusBox is null)
            {
                return;
            }

            _statusBox.text = message;
            _statusBox.messageType = messageType;
            _statusBox.style.display = string.IsNullOrEmpty(message) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private static Dictionary<string, TextSourceEntry> BuildSourceMap(TextSourceTable? sourceTable)
        {
            var map = new Dictionary<string, TextSourceEntry>(StringComparer.Ordinal);
            if (sourceTable == null)
            {
                return map;
            }

            for (var i = 0; i < sourceTable.Entries.Count; i++)
            {
                var entry = sourceTable.Entries[i];
                if (entry is not null && !string.IsNullOrEmpty(entry.Key) && !map.ContainsKey(entry.Key))
                {
                    map[entry.Key] = entry;
                }
            }

            return map;
        }

        private static bool MatchesFilter(TextTranslationEntry entry, TextSourceEntry? sourceEntry, string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return true;
            }

            if (
                entry.Key.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                || entry.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
            )
            {
                return true;
            }

            return sourceEntry is not null && sourceEntry.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
