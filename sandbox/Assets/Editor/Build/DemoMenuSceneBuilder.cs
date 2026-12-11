using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityKits.Sandbox.DemoCommon;

namespace UnityKits.Sandbox.Editor
{
    public static class DemoMenuSceneBuilder
    {
        private static readonly Color _backgroundColor = new Color(0.11f, 0.13f, 0.17f, 1f);
        private static readonly Vector3 _cameraPosition = new Vector3(0f, 1f, -10f);

        [MenuItem("UnityKits/Demo/Build Menu Scene And Register Build Settings")]
        public static void BuildMenuSceneAndRegisterBuildSettings()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var cameraGo = new GameObject("Main Camera");
            cameraGo.tag = "MainCamera";
            var camera = cameraGo.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = _backgroundColor;
            cameraGo.transform.position = _cameraPosition;

            var menuGo = new GameObject("DemoMenu");
            menuGo.AddComponent<DemoMenuController>();

            if (!EditorSceneManager.SaveScene(scene, DemoSceneCatalog.MenuScenePath))
            {
                throw new System.IO.IOException($"メニューシーンの保存に失敗: {DemoSceneCatalog.MenuScenePath}");
            }

            RegisterDemoScenesInBuildSettings();
            AssetDatabase.SaveAssets();
        }

        public static void RegisterDemoScenesInBuildSettings()
        {
            var demoPaths = DemoSceneCatalog.BuildScenePaths;
            var demoSet = new HashSet<string>(demoPaths);
            var ordered = new List<EditorBuildSettingsScene>();

            foreach (var path in demoPaths)
            {
                ordered.Add(new EditorBuildSettingsScene(path, true));
            }

            foreach (var existing in EditorBuildSettings.scenes)
            {
                if (!demoSet.Contains(existing.path))
                {
                    ordered.Add(existing);
                }
            }

            EditorBuildSettings.scenes = ordered.ToArray();
        }
    }
}
