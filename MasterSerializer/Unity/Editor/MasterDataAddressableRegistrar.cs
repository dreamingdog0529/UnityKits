using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEditor;
#if UNITYKITS_MASTERSERIALIZER_ADDRESSABLES
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
#endif

namespace UnityKits.MasterSerializer.Editor
{
    internal static class MasterDataAddressableRegistrar
    {
        public const string DefaultAssetPath = "Assets/MasterData/MasterData.bytes";
        public const string DefaultAddress = "MasterData";
#if UNITYKITS_MASTERSERIALIZER_ADDRESSABLES
        const string GroupName = "MasterData";
#endif

        public static void WriteAndRegister(
            ReadOnlyMemory<byte> binary,
            string assetPath = DefaultAssetPath,
            string address = DefaultAddress
        )
        {
            var normalizedPath = NormalizeAndValidateAssetPath(assetPath);
            var folder = Path.GetDirectoryName(normalizedPath)?.Replace('\\', '/');
            if (folder is null || folder.Length == 0)
            {
                throw new InvalidOperationException($"Cannot resolve parent folder for '{normalizedPath}'.");
            }

            EnsureFolder(folder);

            using (var fs = File.Create(normalizedPath))
            {
                if (MemoryMarshal.TryGetArray(binary, out var segment) && segment.Array != null)
                {
                    fs.Write(segment.Array, segment.Offset, segment.Count);
                }
                else
                {
                    var copy = binary.ToArray();
                    fs.Write(copy, 0, copy.Length);
                }
            }

            AssetDatabase.ImportAsset(normalizedPath);

#if UNITYKITS_MASTERSERIALIZER_ADDRESSABLES
            var settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
            if (settings == null)
            {
                throw new InvalidOperationException(
                    "Addressable Asset Settings not found. Initialize Addressables before running this setup."
                );
            }

            var group = settings.FindGroup(GroupName);
            if (group == null)
            {
                group = settings.CreateGroup(GroupName, false, false, false, null, typeof(BundledAssetGroupSchema));
            }

            var guid = AssetDatabase.AssetPathToGUID(normalizedPath);
            if (string.IsNullOrEmpty(guid))
            {
                throw new InvalidOperationException($"Failed to resolve GUID for '{normalizedPath}'.");
            }

            var entry = settings.CreateOrMoveEntry(guid, group);
            if (entry == null)
            {
                throw new InvalidOperationException($"Failed to create an addressable entry for '{normalizedPath}'.");
            }

            entry.address = address;

            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
#else
            _ = address;
#endif
        }

        static string NormalizeAndValidateAssetPath(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath))
            {
                throw new ArgumentException("Asset path must not be empty or whitespace.", nameof(assetPath));
            }

            var normalized = assetPath.Trim().Replace('\\', '/');
            if (Path.IsPathRooted(normalized) || !normalized.StartsWith("Assets/", StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Asset path '{assetPath}' must be a project-relative path under 'Assets/'.",
                    nameof(assetPath)
                );
            }

            var segments = normalized.Split('/');
            for (var i = 0; i < segments.Length; i++)
            {
                if (segments[i] == ".." || segments[i].Length == 0)
                {
                    throw new ArgumentException(
                        $"Asset path '{assetPath}' contains an invalid path segment.",
                        nameof(assetPath)
                    );
                }
            }

            return normalized;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            var parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            var folderName = Path.GetFileName(path);
            if (parent is null || parent.Length == 0)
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
