using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace SceneScope
{
    // シーン定数はパッケージ内には書き出さず、利用者プロジェクト側へ書き出す
    internal static class SceneConstantsGenerator
    {
        public const string ClassName = "Scenes";
        public const string FileName = ClassName + ".g.cs";
        const string MenuPath = "Tools/SceneScope/Generate Scene Constants";

        [MenuItem(MenuPath)]
        public static void GenerateFromMenu()
        {
            var path = SceneConstantsSettings.instance.OutputFilePath;
            if (Generate())
            {
                Debug.Log($"[SceneScope] シーン定数を生成しました: {path}");
            }
            else
            {
                Debug.Log("[SceneScope] シーン定数に変更はありませんでした。");
            }
        }

        public static bool Generate()
        {
            var settings = SceneConstantsSettings.instance;

            if (!settings.TryGetOutputFilePath(out var path, out var error))
            {
                Debug.LogError($"[SceneScope] シーン定数を生成できませんでした。{error}");
                return false;
            }

            string source;
            try
            {
                source = SceneConstantsCodeBuilder.BuildSource(SceneCatalogCache.BuiltinScenePaths, SceneCatalogCache.AddressableSceneAddresses, settings.NamespaceName, ClassName);
            }
            catch (ArgumentException exception)
            {
                Debug.LogError($"[SceneScope] シーン定数を生成できませんでした。{exception.Message}");
                return false;
            }

            var wrote = false;
            if (!File.Exists(path) || File.ReadAllText(path) != source)
            {
                WriteAtomically(path, source);
                AssetDatabase.ImportAsset(path);
                wrote = true;
            }

            MigratePreviousOutput(settings, path);
            return wrote;
        }

        // 書き込み途中で失敗しても既存の定数ファイルが途中の状態で残らないよう、一時ファイルへ書いてから置き換える
        static void WriteAtomically(string path, string source)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var tempPath = path + ".tmp";
            try
            {
                File.WriteAllText(tempPath, source);
                if (File.Exists(path))
                {
                    File.Replace(tempPath, path, null);
                }
                else
                {
                    File.Move(tempPath, path);
                }
            }
            finally
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
        }

        static void MigratePreviousOutput(SceneConstantsSettings settings, string outputPath)
        {
            var previousPath = settings.LastGeneratedFilePath;
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            if (!string.IsNullOrEmpty(previousPath) && !string.Equals(previousPath, outputPath, StringComparison.Ordinal) && SceneConstantsOutputPath.IsPathUnderAssets(projectRoot, previousPath) && File.Exists(previousPath))
            {
                AssetDatabase.DeleteAsset(previousPath);
                Debug.Log($"[SceneScope] 出力先が変わったため、前の定数ファイル {previousPath} を削除しました。");
            }

            if (!string.Equals(previousPath, outputPath, StringComparison.Ordinal))
            {
                settings.LastGeneratedFilePath = outputPath;
                settings.SaveSettings();
            }
        }
    }
}
