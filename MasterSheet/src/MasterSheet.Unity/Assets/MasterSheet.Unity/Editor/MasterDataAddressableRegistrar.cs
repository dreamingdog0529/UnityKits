using System;
using System.IO;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;

namespace MasterSheet.Unity.Editor
{
    public static class MasterDataAddressableRegistrar
    {
        public const string DefaultAssetPath = "Assets/MasterData/MasterData.bytes";
        public const string DefaultAddress = "MasterData";
        const string GroupName = "MasterData";

        public static void WriteAndRegister(
            byte[] binary,
            string assetPath = DefaultAssetPath,
            string address = DefaultAddress
        )
        {
            var folder = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(folder))
            {
                throw new InvalidOperationException(
                    $"Cannot resolve parent folder for '{assetPath}'."
                );
            }
            EnsureFolder(folder);

            File.WriteAllBytes(assetPath, binary);
            AssetDatabase.ImportAsset(assetPath);

            var settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
            if (settings == null)
            {
                throw new InvalidOperationException(
                    "Addressable Asset Settings not found. Open Window > Asset Management > Addressables > "
                        + "Groups once to initialize Addressables before running this setup."
                );
            }

            var group = settings.FindGroup(GroupName)
                ?? settings.CreateGroup(
                    GroupName,
                    false,
                    false,
                    false,
                    null,
                    typeof(BundledAssetGroupSchema)
                );

            var guid = AssetDatabase.AssetPathToGUID(assetPath);
            if (string.IsNullOrEmpty(guid))
            {
                throw new InvalidOperationException($"Failed to resolve GUID for '{assetPath}'.");
            }

            var entry = settings.CreateOrMoveEntry(guid, group);
            if (entry == null)
            {
                throw new InvalidOperationException(
                    $"Failed to create an addressable entry for '{assetPath}'."
                );
            }
            entry.address = address;

            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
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
    }
}
