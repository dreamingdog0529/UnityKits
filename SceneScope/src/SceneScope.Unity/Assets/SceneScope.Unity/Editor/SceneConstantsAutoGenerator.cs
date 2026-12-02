using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;

namespace SceneScope
{
    // 定数ファイルが存在しないプロジェクトでは、自動再生成でファイルを作らない
    [InitializeOnLoad]
    internal static class SceneConstantsAutoGenerator
    {
        static bool _scheduled;

        static SceneConstantsAutoGenerator()
        {
            EditorBuildSettings.sceneListChanged += Schedule;
            AddressableAssetSettings.OnModificationGlobal += OnAddressablesChanged;
        }

        static void OnAddressablesChanged(AddressableAssetSettings settings, AddressableAssetSettings.ModificationEvent modificationEvent, object data)
        {
            Schedule();
        }

        internal static void Schedule()
        {
            if (_scheduled)
                return;
            _scheduled = true;
            EditorApplication.delayCall += Run;
        }

        static void Run()
        {
            _scheduled = false;

            var settings = SceneConstantsSettings.instance;
            if (!settings.AutoGenerate)
                return;
            if (!File.Exists(settings.OutputFilePath))
                return;

            SceneConstantsGenerator.Generate();
        }
    }

    internal sealed class SceneConstantsAssetPostprocessor : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            var sceneTouched = importedAssets.Concat(deletedAssets).Concat(movedAssets).Any(path => path.EndsWith(".unity"));
            if (sceneTouched)
                SceneConstantsAutoGenerator.Schedule();
        }
    }
}
