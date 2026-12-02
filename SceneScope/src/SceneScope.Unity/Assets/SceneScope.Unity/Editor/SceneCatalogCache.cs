using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;

namespace SceneScope
{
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

        public static bool TryGetBuildSettingsRegistration(string guid, string path, out BuildSettingsRegistration registration)
        {
            EnsureSubscribed();
            EnsureBuiltinIndexBuilt();

            if (!string.IsNullOrEmpty(guid) && _builtinScenesByGuid.TryGetValue(guid, out registration))
                return true;
            if (!string.IsNullOrEmpty(path) && _builtinScenesByPath.TryGetValue(path, out registration))
                return true;

            registration = default;
            return false;
        }

        public static bool TryGetAddressableAddress(string guid, string path, out string address)
        {
            EnsureSubscribed();
            EnsureAddressableIndexBuilt();

            if (!string.IsNullOrEmpty(guid) && _addressableAddressesByGuid.TryGetValue(guid, out address))
                return true;
            if (!string.IsNullOrEmpty(path) && _addressableAddressesByPath.TryGetValue(path, out address))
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

        static void OnAddressablesChanged(AddressableAssetSettings settings, AddressableAssetSettings.ModificationEvent evt, object data)
        {
            _addressableSceneAddresses = null;
            _addressableAddressesByGuid = null;
            _addressableAddressesByPath = null;
        }

        static IReadOnlyList<string> BuildBuiltinScenePaths()
        {
            return EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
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
