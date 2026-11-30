using System;
using System.Collections.Generic;
using System.IO;
using SceneScope;
using SceneScope.TestFixtures;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build.DataBuilders;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SceneScope.Sandbox
{
    /// <summary>
    /// PlayMode テスト（<c>SceneScope.Tests</c>）に要る、テスト専用シーンと Addressables への
    /// 登録を、まとめて用意するエディタ専用の道具です。1回だけ実行する想定で、対象のパスに
    /// ファイルがすでにある場合は、上書きせずに例外にします。
    /// </summary>
    public static class SceneNavigationTestSetup
    {
        const string TestScenesFolder = "Assets/Tests/Scenes";
        static readonly string _testSceneAPath =
            TestScenesFolder + "/" + TestSceneNames.SceneA + ".unity";
        static readonly string _testSceneBPath =
            TestScenesFolder + "/" + TestSceneNames.SceneB + ".unity";
        static readonly string _duplicateTestSceneAPath = TestSceneNames.DuplicateSceneAPath;
        const string TestSceneAddressablePath =
            TestScenesFolder + "/" + TestSceneNames.AddressableScene + ".unity";

        const string AddressableTestGroupName = "SceneNavigatorTests";

        [MenuItem("SceneScope/Setup/Create PlayMode Test Scenes")]
        public static void CreateTestScenes()
        {
            ThrowIfExists(_testSceneAPath);
            ThrowIfExists(_testSceneBPath);
            ThrowIfExists(TestSceneAddressablePath);
            ThrowIfExists(_duplicateTestSceneAPath);

            EnsureFolder(TestScenesFolder);
            EnsureFolder(Path.GetDirectoryName(_duplicateTestSceneAPath).Replace('\\', '/'));

            CreateTestScene(_testSceneAPath);
            CreateTestScene(_testSceneBPath);
            CreateTestScene(TestSceneAddressablePath);
            CreateTestScene(_duplicateTestSceneAPath);

            // TestSceneA/B と、同名シーンの区別を確認するための Duplicate/TestSceneA は
            // ビルトインの SceneReference 経由でロードするので、Build Settings に登録します。
            // TestSceneAddressable は Addressables 経由でしかロードしないので、ここには登録しません。
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes)
            {
                new EditorBuildSettingsScene(_testSceneAPath, true),
                new EditorBuildSettingsScene(_testSceneBPath, true),
                new EditorBuildSettingsScene(_duplicateTestSceneAPath, true),
            };
            EditorBuildSettings.scenes = scenes.ToArray();

            RegisterAddressableTestScene(TestSceneAddressablePath);

            AssetDatabase.SaveAssets();
            Debug.Log(
                "[SceneScope] Created TestSceneA.unity / TestSceneB.unity / TestSceneAddressable.unity / Duplicate/TestSceneA.unity. "
                    + "Added A/B to Build Settings, and registered the Addressable scene in group "
                    + $"'{AddressableTestGroupName}' under address '{TestSceneNames.AddressableSceneAddress}'."
            );
        }

        const string SampleScenePath = "Assets/Scenes/SampleScene.unity";

        /// <summary>
        /// サンドボックスの SampleScene に <see cref="TestLifetimeScope"/>（ライブラリの
        /// SceneLifetimeScope を土台にしたもの）を置きます。PlayMode テストが、Navigator を
        /// 通さずにサンプルシーンを直接再生してから、ISceneNavigator.TryEnterLoadedSceneAsync で
        /// 取り込む流れを試すためです。何度実行しても大丈夫で、サンプルシーンにすでに
        /// スコープがある場合は何もしません。
        /// </summary>
        [MenuItem("SceneScope/Setup/Add Test Scope To Sample Scene")]
        public static void SetupSampleScene()
        {
            var scene = EditorSceneManager.OpenScene(SampleScenePath, OpenSceneMode.Single);
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.GetComponentInChildren<TestLifetimeScope>(true) != null)
                {
                    Debug.Log(
                        "[SceneScope] SampleScene already has a TestLifetimeScope; nothing to do."
                    );
                    return;
                }
            }

            var go = new GameObject("TestLifetimeScope");
            go.AddComponent<TestLifetimeScope>();
            EditorSceneManager.MoveGameObjectToScene(go, scene);

            if (!EditorSceneManager.SaveScene(scene))
            {
                throw new InvalidOperationException("Failed to save the sample scene.");
            }

            Debug.Log("[SceneScope] Added a TestLifetimeScope to SampleScene.");
        }

        static void CreateTestScene(string path)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var go = new GameObject("TestLifetimeScope");
            go.AddComponent<TestLifetimeScope>();

            if (!EditorSceneManager.SaveScene(scene, path))
            {
                throw new InvalidOperationException($"Failed to save scene at '{path}'.");
            }
        }

        static void RegisterAddressableTestScene(string scenePath)
        {
            var settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
            if (settings == null)
            {
                throw new InvalidOperationException(
                    "Addressable Asset Settings not found. Open Window > Asset Management > Addressables > "
                        + "Groups once to initialize Addressables before running this setup."
                );
            }

            var group = settings.FindGroup(AddressableTestGroupName)
                ?? settings.CreateGroup(
                    AddressableTestGroupName,
                    false,
                    false,
                    false,
                    null,
                    typeof(BundledAssetGroupSchema)
                );

            var guid = AssetDatabase.AssetPathToGUID(scenePath);
            if (string.IsNullOrEmpty(guid))
            {
                throw new InvalidOperationException($"Failed to resolve GUID for '{scenePath}'.");
            }

            var entry = settings.CreateOrMoveEntry(guid, group);
            if (entry == null)
            {
                throw new InvalidOperationException(
                    $"Failed to create an addressable entry for '{scenePath}'."
                );
            }
            entry.address = TestSceneNames.AddressableSceneAddress;

            // Play Mode Script が「Use Asset Database (fastest)」になっていないと、PlayMode テストを
            // 動かす前にコンテンツのビルドが要ってしまいます。
            var fastModeIndex = settings.DataBuilders.FindIndex(builder =>
                builder is BuildScriptFastMode
            );
            if (fastModeIndex < 0)
            {
                throw new InvalidOperationException(
                    "BuildScriptFastMode data builder was not found in AddressableAssetSettings.DataBuilders."
                );
            }
            settings.ActivePlayModeDataBuilderIndex = fastModeIndex;

            EditorUtility.SetDirty(settings);
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;

            var parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            var folderName = Path.GetFileName(path);
            if (string.IsNullOrEmpty(parent))
            {
                throw new InvalidOperationException($"Cannot resolve parent folder for '{path}'.");
            }
            if (!AssetDatabase.IsValidFolder(parent))
            {
                EnsureFolder(parent);
            }
            AssetDatabase.CreateFolder(parent, folderName);
        }

        static void ThrowIfExists(string path)
        {
            if (File.Exists(path))
            {
                throw new InvalidOperationException(
                    $"'{path}' already exists. Delete it first if you intend to regenerate it."
                );
            }
        }
    }
}
