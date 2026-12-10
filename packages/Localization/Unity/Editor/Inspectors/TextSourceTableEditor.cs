using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Localization.Editor
{
    [CustomEditor(typeof(TextSourceTable))]
    public sealed class TextSourceTableEditor : UnityEditor.Editor
    {
        private readonly IcuMessageFormatter _formatter = new();

        private string _searchQuery = string.Empty;
        private string _previewArgsText = "count=3";
        private VisualElement? _entriesContainer;
        private HelpBox? _statusBox;

        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            var table = target as TextSourceTable;
            if (table == null)
            {
                return root;
            }

            var headerSection = new VisualElement();
            headerSection.style.marginBottom = 8;
            headerSection.Add(new PropertyField(serializedObject.FindProperty("_tableId")));
            headerSection.Add(new PropertyField(serializedObject.FindProperty("_sourceLocale")));
            headerSection.Add(new PropertyField(serializedObject.FindProperty("_generatedNamespace")));
            headerSection.Add(new PropertyField(serializedObject.FindProperty("_generatedClassName")));
            headerSection.Add(new PropertyField(serializedObject.FindProperty("_generatedOutputFolder")));
            root.Add(headerSection);

            var actionRow = new VisualElement();
            actionRow.style.flexDirection = FlexDirection.Row;
            actionRow.style.marginBottom = 6;

            var regenerateButton = new Button(() => RegenerateKeys(table)) { text = "Regenerate Keys" };
            regenerateButton.style.flexGrow = 1;
            actionRow.Add(regenerateButton);

            var addButton = new Button(() => AddEntry(table)) { text = "+ Add Entry" };
            addButton.style.width = 110;
            actionRow.Add(addButton);

            root.Add(actionRow);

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

            var previewArgsField = new TextField("Preview Args (k=v, ...)") { value = _previewArgsText };
            previewArgsField.style.marginBottom = 8;
            previewArgsField.RegisterValueChangedCallback(evt =>
            {
                _previewArgsText = evt.newValue ?? string.Empty;
                RebuildEntries(table);
            });
            root.Add(previewArgsField);

            _entriesContainer = new VisualElement();
            root.Add(_entriesContainer);

            RebuildEntries(table);
            return root;
        }

        private void RegenerateKeys(TextSourceTable table)
        {
            var settings = TextSourceTablePostprocessor.FindLocalizationSettings();
            var result = TextKeyCodeGenerator.GenerateAndWrite(table, settings, skipWhenKeysUnchangedOverride: false);

            if (!result.IsSuccess)
            {
                var messages = new List<string>(result.Errors.Count);
                for (var i = 0; i < result.Errors.Count; i++)
                {
                    messages.Add(result.Errors[i].ToString());
                }

                SetStatus(string.Join("\n", messages), HelpBoxMessageType.Error);
                return;
            }

            if (
                result.Status == CodeGenStatus.Generated
                && result.OutputPath.StartsWith("Assets/", StringComparison.Ordinal)
            )
            {
                AssetDatabase.ImportAsset(result.OutputPath, ImportAssetOptions.ForceUpdate);
            }

            SetStatus($"CodeGen {result.Status}: {result.OutputPath}", HelpBoxMessageType.Info);
        }

        private void AddEntry(TextSourceTable table)
        {
            Undo.RecordObject(table, "Add Text Source Entry");
            table.Entries.Add(new TextSourceEntry(string.Empty, string.Empty, string.Empty));
            EditorUtility.SetDirty(table);
            RebuildEntries(table);
        }

        private void RebuildEntries(TextSourceTable table)
        {
            if (_entriesContainer is null)
            {
                return;
            }

            _entriesContainer.Clear();

            var previewArgs = ParsePreviewArgs(_previewArgsText);
            var locale = LocaleCode.TryParse(table.SourceLocale, out var parsedLocale)
                ? parsedLocale
                : LocaleCode.Parse("en");

            var countLabel = new Label($"Entries ({table.Entries.Count})");
            countLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            countLabel.style.marginBottom = 4;
            _entriesContainer.Add(countLabel);

            for (var i = 0; i < table.Entries.Count; i++)
            {
                var entry = table.Entries[i];
                if (entry is null || !MatchesFilter(entry, _searchQuery))
                {
                    continue;
                }

                _entriesContainer.Add(CreateEntryCard(table, entry, i, locale, previewArgs));
            }
        }

        private VisualElement CreateEntryCard(
            TextSourceTable table,
            TextSourceEntry entry,
            int index,
            LocaleCode locale,
            IReadOnlyDictionary<string, object?> previewArgs
        )
        {
            var card = new VisualElement();
            card.style.borderTopWidth = 1;
            card.style.borderBottomWidth = 1;
            card.style.borderLeftWidth = 2;
            card.style.borderRightWidth = 1;
            var borderColor = new Color(0.3f, 0.3f, 0.3f, 0.8f);
            card.style.borderTopColor = borderColor;
            card.style.borderBottomColor = borderColor;
            card.style.borderLeftColor = borderColor;
            card.style.borderRightColor = borderColor;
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
                Undo.RecordObject(table, "Edit Text Source Key");
                entry.Key = evt.newValue ?? string.Empty;
                EditorUtility.SetDirty(table);
            });
            topRow.Add(keyField);

            var removeButton = new Button(() =>
            {
                Undo.RecordObject(table, "Remove Text Source Entry");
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

            var textField = new TextField("Text") { value = entry.Text, multiline = true };
            var validationBox = new HelpBox(string.Empty, HelpBoxMessageType.Error);
            var previewLabel = new Label();
            previewLabel.style.whiteSpace = WhiteSpace.Normal;
            previewLabel.style.color = new Color(0.65f, 0.82f, 0.95f, 1f);
            previewLabel.style.marginTop = 2;

            void UpdateValidationAndPreview(string text)
            {
                var parseResult = IcuPlaceholderExtractor.Parse(text);
                if (!parseResult.IsValid)
                {
                    validationBox.text = $"ICU Syntax Error: {parseResult.ErrorMessage}";
                    validationBox.style.display = DisplayStyle.Flex;
                    previewLabel.style.display = DisplayStyle.None;
                    card.style.borderLeftColor = new Color(0.9f, 0.25f, 0.25f, 1f);
                    return;
                }

                validationBox.style.display = DisplayStyle.None;
                card.style.borderLeftColor = borderColor;

                if (parseResult.Placeholders.Count > 0 || IcuMessageFormatter.NeedsFormatting(text))
                {
                    var formatted = _formatter.Format(locale, text, previewArgs);
                    previewLabel.text = $"Preview: {formatted}";
                    previewLabel.style.display = DisplayStyle.Flex;
                }
                else
                {
                    previewLabel.style.display = DisplayStyle.None;
                }
            }

            textField.RegisterValueChangedCallback(evt =>
            {
                Undo.RecordObject(table, "Edit Text Source Text");
                entry.Text = evt.newValue ?? string.Empty;
                EditorUtility.SetDirty(table);
                UpdateValidationAndPreview(entry.Text);
            });
            card.Add(textField);

            var commentField = new TextField("Comment") { value = entry.Comment };
            commentField.RegisterValueChangedCallback(evt =>
            {
                Undo.RecordObject(table, "Edit Text Source Comment");
                entry.Comment = evt.newValue ?? string.Empty;
                EditorUtility.SetDirty(table);
            });
            card.Add(commentField);

            card.Add(validationBox);
            card.Add(previewLabel);

            UpdateValidationAndPreview(entry.Text);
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

        private static bool MatchesFilter(TextSourceEntry entry, string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return true;
            }

            return entry.Key.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                || entry.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                || entry.Comment.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static IReadOnlyDictionary<string, object?> ParsePreviewArgs(string? input)
        {
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(input))
            {
                return result;
            }

            var pairs = input.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < pairs.Length; i++)
            {
                var part = pairs[i];
                var equalsIndex = part.IndexOf('=');
                if (equalsIndex <= 0)
                {
                    continue;
                }

                var key = part.Substring(0, equalsIndex).Trim();
                var rawValue = part.Substring(equalsIndex + 1).Trim();
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                if (int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intValue))
                {
                    result[key] = intValue;
                }
                else if (
                    double.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleValue)
                )
                {
                    result[key] = doubleValue;
                }
                else if (bool.TryParse(rawValue, out var boolValue))
                {
                    result[key] = boolValue;
                }
                else
                {
                    result[key] = rawValue;
                }
            }

            return result;
        }
    }
}
