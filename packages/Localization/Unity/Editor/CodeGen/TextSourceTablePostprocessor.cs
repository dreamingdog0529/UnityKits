using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace UnityKits.Localization.Editor
{
    public sealed class TextSourceTablePostprocessor : AssetPostprocessor
    {
        private static bool _isGenerating;

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths
        )
        {
            if (_isGenerating || importedAssets is null || importedAssets.Length == 0)
            {
                return;
            }

            var tablesToProcess = new List<TextSourceTable>();
            for (var i = 0; i < importedAssets.Length; i++)
            {
                var path = importedAssets[i];
                if (!path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var table = AssetDatabase.LoadAssetAtPath<TextSourceTable>(path);
                if (table != null)
                {
                    tablesToProcess.Add(table);
                }
            }

            if (tablesToProcess.Count == 0)
            {
                return;
            }

            var settings = FindLocalizationSettings();
            if (settings != null && !settings.AutoGenerateKeysOnImport)
            {
                return;
            }

            GenerateForTables(tablesToProcess, settings, skipWhenKeysUnchangedOverride: null);
        }

        [MenuItem("Tools/UnityKits/Localization/Regenerate All Keys")]
        public static void RegenerateAllKeys()
        {
            var settings = FindLocalizationSettings();
            var guids = AssetDatabase.FindAssets("t:TextSourceTable");
            var tables = new List<TextSourceTable>(guids.Length);

            for (var i = 0; i < guids.Length; i++)
            {
                var assetPath = AssetDatabase.GUIDToAssetPath(guids[i]);
                var table = AssetDatabase.LoadAssetAtPath<TextSourceTable>(assetPath);
                if (table != null)
                {
                    tables.Add(table);
                }
            }

            var (generated, skipped, failed) = GenerateForTables(
                tables,
                settings,
                skipWhenKeysUnchangedOverride: false
            );
            Debug.Log(
                $"[UnityKits.Localization] Regenerate All Keys completed: {generated} generated, {skipped} skipped, {failed} failed."
            );
        }

        internal static LocalizationSettings? FindLocalizationSettings()
        {
            var guids = AssetDatabase.FindAssets("t:LocalizationSettings");
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var settings = AssetDatabase.LoadAssetAtPath<LocalizationSettings>(path);
                if (settings != null)
                {
                    return settings;
                }
            }

            return null;
        }

        internal static (int Generated, int Skipped, int Failed) GenerateForTables(
            IReadOnlyList<TextSourceTable> tables,
            LocalizationSettings? settings,
            bool? skipWhenKeysUnchangedOverride
        )
        {
            var generatedCount = 0;
            var skippedCount = 0;
            var failedCount = 0;
            var pathsToImport = new List<string>();

            _isGenerating = true;
            try
            {
                for (var i = 0; i < tables.Count; i++)
                {
                    var table = tables[i];
                    if (table == null)
                    {
                        continue;
                    }

                    TextKeyCodeGenResult result;
                    try
                    {
                        result = TextKeyCodeGenerator.GenerateAndWrite(
                            table,
                            settings,
                            skipWhenKeysUnchangedOverride: skipWhenKeysUnchangedOverride
                        );
                    }
                    catch (Exception ex)
                    {
                        failedCount++;
                        Debug.LogError(
                            $"[UnityKits.Localization] CodeGen threw for '{table.ResolvedTableId}': {ex.Message}",
                            table
                        );
                        continue;
                    }

                    if (!result.IsSuccess)
                    {
                        failedCount++;
                        for (var e = 0; e < result.Errors.Count; e++)
                        {
                            Debug.LogError(
                                $"[UnityKits.Localization] CodeGen failed for '{table.ResolvedTableId}': {result.Errors[e]}",
                                table
                            );
                        }
                    }
                    else if (result.Status == CodeGenStatus.Generated)
                    {
                        generatedCount++;
                        if (result.OutputPath.StartsWith("Assets/", StringComparison.Ordinal))
                        {
                            pathsToImport.Add(result.OutputPath);
                        }
                    }
                    else
                    {
                        skippedCount++;
                    }
                }
            }
            finally
            {
                _isGenerating = false;
            }

            if (pathsToImport.Count > 0)
            {
                AssetDatabase.StartAssetEditing();
                try
                {
                    for (var i = 0; i < pathsToImport.Count; i++)
                    {
                        AssetDatabase.ImportAsset(pathsToImport[i], ImportAssetOptions.ForceUpdate);
                    }
                }
                finally
                {
                    AssetDatabase.StopAssetEditing();
                }
            }

            return (generatedCount, skippedCount, failedCount);
        }
    }
}
