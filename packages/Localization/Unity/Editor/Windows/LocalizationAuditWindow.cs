using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Localization.Editor
{
    public sealed class LocalizationAuditWindow : EditorWindow
    {
        private Label? _summaryLabel;
        private Label? _statusLabel;
        private ScrollView? _issuesScrollView;
        private ObjectField? _exchangeTargetField;
        private Toggle? _clearExistingToggle;

        [MenuItem("Tools/UnityKits/Localization/Audit Window")]
        public static void OpenWindow()
        {
            var window = GetWindow<LocalizationAuditWindow>();
            window.titleContent = new GUIContent("Localization Audit");
            window.minSize = new Vector2(560f, 400f);
            window.Show();
        }

        public void CreateGUI()
        {
            var root = rootVisualElement;
            root.style.paddingTop = 8;
            root.style.paddingBottom = 8;
            root.style.paddingLeft = 10;
            root.style.paddingRight = 10;

            var titleLabel = new Label("UnityKits.Localization — Audit & Tools");
            titleLabel.style.fontSize = 15;
            titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            titleLabel.style.marginBottom = 8;
            root.Add(titleLabel);

            var actionRow = new VisualElement();
            actionRow.style.flexDirection = FlexDirection.Row;
            actionRow.style.marginBottom = 8;

            var validateButton = new Button(RunValidation) { text = "Validate All" };
            validateButton.style.flexGrow = 1;
            actionRow.Add(validateButton);

            var regenButton = new Button(RunRegenerateAllKeys) { text = "Regenerate All Keys" };
            regenButton.style.flexGrow = 1;
            actionRow.Add(regenButton);

            var syncButton = new Button(RunSyncAllTranslations) { text = "Sync All Translations" };
            syncButton.style.flexGrow = 1;
            actionRow.Add(syncButton);

            root.Add(actionRow);

            var exchangeBox = new VisualElement();
            exchangeBox.style.borderTopWidth = 1;
            exchangeBox.style.borderBottomWidth = 1;
            exchangeBox.style.borderLeftWidth = 1;
            exchangeBox.style.borderRightWidth = 1;
            var borderColor = new Color(0.3f, 0.3f, 0.3f, 0.8f);
            exchangeBox.style.borderTopColor = borderColor;
            exchangeBox.style.borderBottomColor = borderColor;
            exchangeBox.style.borderLeftColor = borderColor;
            exchangeBox.style.borderRightColor = borderColor;
            exchangeBox.style.paddingTop = 6;
            exchangeBox.style.paddingBottom = 6;
            exchangeBox.style.paddingLeft = 8;
            exchangeBox.style.paddingRight = 8;
            exchangeBox.style.marginBottom = 8;

            var exchangeTitle = new Label("Import / Export (JSON & RFC 4180 CSV)");
            exchangeTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            exchangeTitle.style.marginBottom = 4;
            exchangeBox.Add(exchangeTitle);

            _exchangeTargetField = new ObjectField("Target Table (Source or Translation)")
            {
                objectType = typeof(ScriptableObject),
                allowSceneObjects = false,
            };
            exchangeBox.Add(_exchangeTargetField);

            _clearExistingToggle = new Toggle("Clear Existing Entries on Import") { value = false };
            _clearExistingToggle.style.marginBottom = 4;
            exchangeBox.Add(_clearExistingToggle);

            var exchangeButtons = new VisualElement();
            exchangeButtons.style.flexDirection = FlexDirection.Row;

            var exportJsonButton = new Button(ExportSelectedAsJson) { text = "Export JSON" };
            exportJsonButton.style.flexGrow = 1;
            exchangeButtons.Add(exportJsonButton);

            var importJsonButton = new Button(ImportSelectedFromJson) { text = "Import JSON" };
            importJsonButton.style.flexGrow = 1;
            exchangeButtons.Add(importJsonButton);

            var exportCsvButton = new Button(ExportSelectedAsCsv) { text = "Export CSV" };
            exportCsvButton.style.flexGrow = 1;
            exchangeButtons.Add(exportCsvButton);

            var importCsvButton = new Button(ImportSelectedFromCsv) { text = "Import CSV" };
            importCsvButton.style.flexGrow = 1;
            exchangeButtons.Add(importCsvButton);

            exchangeBox.Add(exchangeButtons);
            root.Add(exchangeBox);

            _summaryLabel = new Label("Click 'Validate All' to audit all localization tables.");
            _summaryLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _summaryLabel.style.marginBottom = 4;
            root.Add(_summaryLabel);

            _issuesScrollView = new ScrollView();
            _issuesScrollView.style.flexGrow = 1;
            root.Add(_issuesScrollView);

            _statusLabel = new Label(string.Empty);
            _statusLabel.style.marginTop = 6;
            _statusLabel.style.color = new Color(0.75f, 0.75f, 0.75f, 1f);
            root.Add(_statusLabel);
        }

        private void RunValidation()
        {
            var sources = LoadAllAssets<TextSourceTable>("t:TextSourceTable");
            var translations = LoadAllAssets<TextTranslationTable>("t:TextTranslationTable");
            var report = LocalizationValidator.ValidateAll(sources, translations);

            if (_summaryLabel is not null)
            {
                _summaryLabel.text =
                    $"Sources: {sources.Count} | Translations: {translations.Count} | Errors: {report.ErrorCount} | Warnings: {report.WarningCount}";
            }

            if (_issuesScrollView is null)
            {
                return;
            }

            _issuesScrollView.Clear();

            if (report.IsClean)
            {
                var cleanBox = new HelpBox(
                    "All localization tables passed validation with no issues.",
                    HelpBoxMessageType.Info
                );
                _issuesScrollView.Add(cleanBox);
                SetStatus("Validation completed cleanly.");
                return;
            }

            var tableLookup = BuildTableAssetLookup(sources, translations);

            for (var i = 0; i < report.Issues.Count; i++)
            {
                var issue = report.Issues[i];
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.paddingTop = 3;
                row.style.paddingBottom = 3;
                row.style.borderBottomWidth = 1;
                row.style.borderBottomColor = new Color(0.25f, 0.25f, 0.25f, 0.6f);

                var severityLabel = new Label(issue.Severity == ValidationIssueSeverity.Error ? "[ERR]" : "[WARN]");
                severityLabel.style.width = 52;
                severityLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
                severityLabel.style.color =
                    issue.Severity == ValidationIssueSeverity.Error
                        ? new Color(0.95f, 0.3f, 0.3f, 1f)
                        : new Color(0.95f, 0.75f, 0.25f, 1f);
                row.Add(severityLabel);

                var messageLabel = new Label(
                    $"({issue.TableId}/{issue.LocaleCode}) [{issue.Kind}] {issue.Key}: {issue.Message}"
                );
                messageLabel.style.flexGrow = 1;
                messageLabel.style.whiteSpace = WhiteSpace.Normal;
                row.Add(messageLabel);

                if (tableLookup.TryGetValue((issue.TableId, issue.LocaleCode), out var asset))
                {
                    var pingButton = new Button(() => EditorGUIUtility.PingObject(asset)) { text = "Select" };
                    pingButton.style.width = 56;
                    row.Add(pingButton);
                }

                _issuesScrollView.Add(row);
            }

            SetStatus($"Validation completed: {report.ErrorCount} errors, {report.WarningCount} warnings.");
        }

        private void RunRegenerateAllKeys()
        {
            TextSourceTablePostprocessor.RegenerateAllKeys();
            SetStatus("Regenerate All Keys finished. See Console for details.");
        }

        private void RunSyncAllTranslations()
        {
            var sources = LoadAllAssets<TextSourceTable>("t:TextSourceTable");
            var translations = LoadAllAssets<TextTranslationTable>("t:TextTranslationTable");

            var sourceById = new Dictionary<string, TextSourceTable>(StringComparer.Ordinal);
            for (var i = 0; i < sources.Count; i++)
            {
                var id = sources[i].ResolvedTableId;
                if (!sourceById.ContainsKey(id))
                {
                    sourceById[id] = sources[i];
                }
            }

            var syncedTables = 0;
            var totalAdded = 0;

            for (var i = 0; i < translations.Count; i++)
            {
                var translation = translations[i];
                var source = translation.SourceTable;
                if (source == null)
                {
                    sourceById.TryGetValue(translation.ResolvedTableId, out source);
                }

                if (source == null)
                {
                    continue;
                }

                var result = TranslationSyncUtility.Sync(source, translation, removeExtraKeys: false);
                syncedTables++;
                totalAdded += result.AddedCount;
            }

            AssetDatabase.SaveAssets();
            SetStatus($"Synced {syncedTables} translation tables (+{totalAdded} entries added).");
            RunValidation();
        }

        private void ExportSelectedAsJson()
        {
            var targetObject = _exchangeTargetField?.value;
            if (targetObject is TextSourceTable sourceTable)
            {
                var path = EditorUtility.SaveFilePanel(
                    "Export Source Table JSON",
                    string.Empty,
                    $"{sourceTable.ResolvedTableId}.source.json",
                    "json"
                );
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                var json = LocalizationJsonExchange.ExportSourceTable(sourceTable);
                File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                SetStatus($"Exported source table JSON to '{path}'.");
            }
            else if (targetObject is TextTranslationTable translationTable)
            {
                var path = EditorUtility.SaveFilePanel(
                    "Export Translation Table JSON",
                    string.Empty,
                    $"{translationTable.ResolvedTableId}.{translationTable.LocaleCode}.json",
                    "json"
                );
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                var json = LocalizationJsonExchange.ExportTranslationTable(translationTable);
                File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                SetStatus($"Exported translation table JSON to '{path}'.");
            }
            else
            {
                SetStatus("Select a TextSourceTable or TextTranslationTable asset first.");
            }
        }

        private void ImportSelectedFromJson()
        {
            var targetObject = _exchangeTargetField?.value;
            var clearExisting = _clearExistingToggle is not null && _clearExistingToggle.value;

            if (targetObject is TextSourceTable sourceTable)
            {
                var path = EditorUtility.OpenFilePanel("Import Source Table JSON", string.Empty, "json");
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                Undo.RecordObject(sourceTable, "Import Source Table JSON");
                var count = LocalizationJsonExchange.ImportSourceTable(
                    sourceTable,
                    File.ReadAllText(path, Encoding.UTF8),
                    clearExisting
                );
                AssetDatabase.SaveAssets();
                SetStatus($"Imported {count} source entries from '{path}'.");
            }
            else if (targetObject is TextTranslationTable translationTable)
            {
                var path = EditorUtility.OpenFilePanel("Import Translation Table JSON", string.Empty, "json");
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                Undo.RecordObject(translationTable, "Import Translation Table JSON");
                var count = LocalizationJsonExchange.ImportTranslationTable(
                    translationTable,
                    File.ReadAllText(path, Encoding.UTF8),
                    clearExisting
                );
                AssetDatabase.SaveAssets();
                SetStatus($"Imported {count} translation entries from '{path}'.");
            }
            else
            {
                SetStatus("Select a TextSourceTable or TextTranslationTable asset first.");
            }
        }

        private void ExportSelectedAsCsv()
        {
            var targetObject = _exchangeTargetField?.value;
            if (targetObject is TextSourceTable sourceTable)
            {
                var path = EditorUtility.SaveFilePanel(
                    "Export Source Table CSV",
                    string.Empty,
                    $"{sourceTable.ResolvedTableId}.source.csv",
                    "csv"
                );
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                var csv = LocalizationCsvExchange.ExportSourceTable(sourceTable);
                File.WriteAllText(path, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                SetStatus($"Exported source table CSV to '{path}'.");
            }
            else if (targetObject is TextTranslationTable translationTable)
            {
                var path = EditorUtility.SaveFilePanel(
                    "Export Translation Table CSV",
                    string.Empty,
                    $"{translationTable.ResolvedTableId}.{translationTable.LocaleCode}.csv",
                    "csv"
                );
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                var csv = LocalizationCsvExchange.ExportTranslationTable(translationTable);
                File.WriteAllText(path, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                SetStatus($"Exported translation table CSV to '{path}'.");
            }
            else
            {
                SetStatus("Select a TextSourceTable or TextTranslationTable asset first.");
            }
        }

        private void ImportSelectedFromCsv()
        {
            var targetObject = _exchangeTargetField?.value;
            var clearExisting = _clearExistingToggle is not null && _clearExistingToggle.value;

            if (targetObject is TextSourceTable sourceTable)
            {
                var path = EditorUtility.OpenFilePanel("Import Source Table CSV", string.Empty, "csv");
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                Undo.RecordObject(sourceTable, "Import Source Table CSV");
                var count = LocalizationCsvExchange.ImportSourceTable(
                    sourceTable,
                    File.ReadAllText(path, Encoding.UTF8),
                    clearExisting
                );
                AssetDatabase.SaveAssets();
                SetStatus($"Imported {count} source entries from '{path}'.");
            }
            else if (targetObject is TextTranslationTable translationTable)
            {
                var path = EditorUtility.OpenFilePanel("Import Translation Table CSV", string.Empty, "csv");
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                Undo.RecordObject(translationTable, "Import Translation Table CSV");
                var count = LocalizationCsvExchange.ImportTranslationTable(
                    translationTable,
                    File.ReadAllText(path, Encoding.UTF8),
                    clearExisting
                );
                AssetDatabase.SaveAssets();
                SetStatus($"Imported {count} translation entries from '{path}'.");
            }
            else
            {
                SetStatus("Select a TextSourceTable or TextTranslationTable asset first.");
            }
        }

        private void SetStatus(string message)
        {
            if (_statusLabel is not null)
            {
                _statusLabel.text = message;
            }
        }

        private static List<T> LoadAllAssets<T>(string filter)
            where T : UnityEngine.Object
        {
            var guids = AssetDatabase.FindAssets(filter);
            var list = new List<T>(guids.Length);
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var asset = AssetDatabase.LoadAssetAtPath<T>(path);
                if (asset != null)
                {
                    list.Add(asset);
                }
            }

            return list;
        }

        private static Dictionary<(string TableId, string LocaleCode), UnityEngine.Object> BuildTableAssetLookup(
            List<TextSourceTable> sources,
            List<TextTranslationTable> translations
        )
        {
            var lookup = new Dictionary<(string, string), UnityEngine.Object>();
            for (var i = 0; i < sources.Count; i++)
            {
                lookup[(sources[i].ResolvedTableId, sources[i].SourceLocale)] = sources[i];
            }

            for (var i = 0; i < translations.Count; i++)
            {
                lookup[(translations[i].ResolvedTableId, translations[i].LocaleCode)] = translations[i];
            }

            return lookup;
        }
    }
}
