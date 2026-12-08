#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;

namespace UnityKits.SaveData.Editor
{
    // NuGetForUnity が復元したアナライザー DLL を Unity がマネージドプラグインとして扱い参照検証に失敗するため、この fixer がプラグインの参照検証を無効にする
    internal sealed partial class RoslynAnalyzerImportFixer : AssetPostprocessor
    {
        private const string FixedLabel = "UnityKits.SaveData.AnalyzerImportFixed";
        private const string RoslynAnalyzerLabel = "RoslynAnalyzer";

        private static readonly PropertyInfo? _validateReferencesProperty = typeof(PluginImporter).GetProperty(
            "ValidateReferences",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
        );

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths
        )
        {
            if (importedAssets == null || importedAssets.Length == 0)
            {
                return;
            }

            foreach (var path in importedAssets)
            {
                TryFix(path);
            }
        }

        [OnCodeLoaded]
        private static void FixExistingAnalyzersOnLoad()
        {
            EditorApplication.delayCall += () =>
            {
                try
                {
                    foreach (var path in EnumerateAnalyzerDllAssetPaths())
                    {
                        TryFix(path);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning(
                        $"[UnityKits.SaveData] Failed to fix Roslyn analyzer import settings: {ex.Message}"
                    );
                }
            };
        }

        private static System.Collections.Generic.IEnumerable<string> EnumerateAnalyzerDllAssetPaths()
        {
            if (!Directory.Exists("Assets"))
            {
                yield break;
            }

            foreach (var fullPath in Directory.EnumerateFiles("Assets", "*.dll", SearchOption.AllDirectories))
            {
                var assetPath = fullPath.Replace('\\', '/');
                if (IsAnalyzerDllPath(assetPath))
                {
                    yield return assetPath;
                }
            }
        }

        private static bool IsAnalyzerDllPath(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath) || !assetPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var normalized = assetPath.Replace('\\', '/');
            return normalized.IndexOf("/analyzers/", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void TryFix(string assetPath)
        {
            if (!IsAnalyzerDllPath(assetPath))
            {
                return;
            }

            if (AssetImporter.GetAtPath(assetPath) is not PluginImporter plugin)
            {
                return;
            }

            var labels = AssetDatabase.GetLabels(plugin);
            if (labels.Contains(FixedLabel))
            {
                return;
            }

            plugin.SetCompatibleWithAnyPlatform(false);
            plugin.SetCompatibleWithEditor(false);
            SetValidateReferences(plugin, false);

            var newLabels = labels
                .Append(RoslynAnalyzerLabel)
                .Append(FixedLabel)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            AssetDatabase.SetLabels(plugin, newLabels);

            plugin.SaveAndReimport();
        }

        private static void SetValidateReferences(PluginImporter plugin, bool value)
        {
            if (_validateReferencesProperty == null)
            {
                Debug.LogWarning(
                    "[UnityKits.SaveData] PluginImporter.ValidateReferences is unavailable; "
                        + "disable Validate References manually on analyzer DLLs under Assets/Packages/**/analyzers/**."
                );
                return;
            }

            _validateReferencesProperty.SetValue(plugin, value);
        }
    }
}
