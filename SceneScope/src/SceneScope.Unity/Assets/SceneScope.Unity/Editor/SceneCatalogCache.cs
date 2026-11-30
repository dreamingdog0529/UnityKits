using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;

namespace SceneScope
{
    /// <summary>
    /// Build Settings のシーン一覧と、Addressables のシーンエントリ一覧を、プロセス内に
    /// キャッシュします。<see cref="SceneKeyPropertyDrawer"/> の OnGUI が再描画のたびに
    /// 最初から走査し直すのを避けるため、キャッシュは最初のアクセスでだけ作って、
    /// <see cref="EditorBuildSettings.sceneListChanged"/> と
    /// <see cref="AddressableAssetSettings.OnModificationGlobal"/> を購読して、実際に何か
    /// 変わったときだけ作り直します。Addressables パッケージ自体の BuiltinSceneCache と
    /// 同じ「遅れて作って、イベントで無効化する」やり方です。
    /// </summary>
    internal static class SceneCatalogCache
    {
        public readonly struct BuildSettingsRegistration
        {
            public readonly bool Enabled;

            public BuildSettingsRegistration(bool enabled)
            {
                Enabled = enabled;
            }
        }

        static IReadOnlyList<string> _builtinScenePaths;
        static IReadOnlyList<string> _addressableSceneAddresses;
        static IReadOnlyDictionary<string, BuildSettingsRegistration> _builtinScenesByGuid;
        static IReadOnlyDictionary<string, BuildSettingsRegistration> _builtinScenesByPath;
        static IReadOnlyDictionary<string, string> _addressableAddressesByGuid;
        static IReadOnlyDictionary<string, string> _addressableAddressesByPath;
        static bool _subscribed;

        public static IReadOnlyList<string> BuiltinScenePaths
        {
            get
            {
                EnsureSubscribed();
                return _builtinScenePaths ??= BuildBuiltinScenePaths();
            }
        }

        public static IReadOnlyList<string> AddressableSceneAddresses
        {
            get
            {
                EnsureSubscribed();
                return _addressableSceneAddresses ??= BuildAddressableSceneAddresses();
            }
        }

        /// <summary>
        /// シーンの Build Settings への登録状態を、アセットの GUID かパスで探します
        /// （GUID を先に試します）。Build Settings にまったく登録されていなければ <c>false</c> を返します。
        /// </summary>
        public static bool TryGetBuildSettingsRegistration(
            string guid,
            string path,
            out BuildSettingsRegistration registration
        )
        {
            EnsureSubscribed();
            EnsureBuiltinIndexBuilt();

            if (
                !string.IsNullOrEmpty(guid)
                && _builtinScenesByGuid.TryGetValue(guid, out registration)
            )
                return true;
            if (
                !string.IsNullOrEmpty(path)
                && _builtinScenesByPath.TryGetValue(path, out registration)
            )
                return true;

            registration = default;
            return false;
        }

        /// <summary>
        /// シーンの Addressables アドレスを、アセットの GUID かパスで探します
        /// （GUID を先に試します）。Addressable として登録されていなければ <c>false</c> を返します。
        /// </summary>
        public static bool TryGetAddressableAddress(string guid, string path, out string address)
        {
            EnsureSubscribed();
            EnsureAddressableIndexBuilt();

            if (
                !string.IsNullOrEmpty(guid)
                && _addressableAddressesByGuid.TryGetValue(guid, out address)
            )
                return true;
            if (
                !string.IsNullOrEmpty(path)
                && _addressableAddressesByPath.TryGetValue(path, out address)
            )
                return true;

            address = null;
            return false;
        }

        static void EnsureSubscribed()
        {
            if (_subscribed)
                return;
            _subscribed = true;
            EditorBuildSettings.sceneListChanged += OnBuiltinScenesChanged;
            AddressableAssetSettings.OnModificationGlobal += OnAddressablesChanged;
        }

        static void OnBuiltinScenesChanged()
        {
            _builtinScenePaths = null;
            _builtinScenesByGuid = null;
            _builtinScenesByPath = null;
        }

        static void OnAddressablesChanged(
            AddressableAssetSettings settings,
            AddressableAssetSettings.ModificationEvent evt,
            object data
        )
        {
            _addressableSceneAddresses = null;
            _addressableAddressesByGuid = null;
            _addressableAddressesByPath = null;
        }

        static IReadOnlyList<string> BuildBuiltinScenePaths()
        {
            // パスごと渡します。同名のシーンが別フォルダーにあっても、定数生成と
            // 実行時参照の両方で区別できるようにするためです。
            return EditorBuildSettings
                .scenes.Where(scene => scene.enabled)
                .Select(scene => scene.path)
                .ToArray();
        }

        static void EnsureBuiltinIndexBuilt()
        {
            if (_builtinScenesByGuid != null)
                return;

            var byGuid = new Dictionary<string, BuildSettingsRegistration>();
            var byPath = new Dictionary<string, BuildSettingsRegistration>();
            foreach (var scene in EditorBuildSettings.scenes)
            {
                var registration = new BuildSettingsRegistration(scene.enabled);
                byGuid[scene.guid.ToString()] = registration;
                byPath[scene.path] = registration;
            }
            _builtinScenesByGuid = byGuid;
            _builtinScenesByPath = byPath;
        }

        static IReadOnlyList<string> BuildAddressableSceneAddresses()
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
                return Array.Empty<string>();

            var entries = new List<AddressableAssetEntry>();
            settings.GetAllAssets(entries, false, null, entry => entry.IsScene);
            return entries.Select(entry => entry.address).ToArray();
        }

        static void EnsureAddressableIndexBuilt()
        {
            if (_addressableAddressesByGuid != null)
                return;

            var byGuid = new Dictionary<string, string>();
            var byPath = new Dictionary<string, string>();
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings != null)
            {
                var entries = new List<AddressableAssetEntry>();
                settings.GetAllAssets(entries, false, null, entry => entry.IsScene);
                foreach (var entry in entries)
                {
                    byGuid[entry.guid] = entry.address;
                    byPath[entry.AssetPath] = entry.address;
                }
            }
            _addressableAddressesByGuid = byGuid;
            _addressableAddressesByPath = byPath;
        }
    }
}
