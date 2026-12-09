using System;
using System.Collections.Generic;
using UnityEngine;
using UnityKits.MasterSerializer.Unity;

namespace UnityKits.MasterSerializer.Editor
{
    public enum MasterStoreKind
    {
        GoogleSheets,
        Csv,
    }

    [Serializable]
    public sealed class MasterNamespaceEntry
    {
        [SerializeField, Tooltip("Namespace key as returned by IMasterTableRegistryProvider.GetRegistries().")]
        string _namespaceName = string.Empty;

        [
            SerializeField,
            Tooltip(
                "Google Sheets spreadsheet ID for this namespace. Leave empty to have Sync Templates create one and fill this in."
            )
        ]
        string _spreadsheetId = string.Empty;

        public string NamespaceName => _namespaceName;

        public string SpreadsheetId => _spreadsheetId;

        internal void SetSpreadsheetId(string spreadsheetId) => _spreadsheetId = spreadsheetId;
    }

    [CreateAssetMenu(fileName = "MasterDataImportSettings", menuName = "MasterSerializer/Import Settings")]
    public sealed class MasterDataImportSettings : ScriptableObject
    {
        [SerializeField, Tooltip("Which store the master data is read from.")]
        MasterStoreKind _storeKind = MasterStoreKind.GoogleSheets;

        [SerializeField, Tooltip("Project-relative directory that holds one CSV file per master table.")]
        string _csvRootDirectory = "MasterData/csv";

        [SerializeField, Tooltip("Output path for the exported master-schema.json manifest used by CLI tooling.")]
        string _schemaManifestPath = "MasterData/master-schema.json";

        [
            SerializeField,
            Tooltip(
                "Master data version. Spreadsheets are placed under a 'v<version>' folder below the Drive root folder."
            )
        ]
        string _masterDataVersion = "1.0.0";

        [SerializeField, Tooltip("ID of the Google Drive folder that owns the versioned master data layout.")]
        string _driveRootFolderId = string.Empty;

        [SerializeField, Tooltip("Namespace-to-spreadsheet mappings.")]
        MasterNamespaceEntry[] _namespaces = Array.Empty<MasterNamespaceEntry>();

        [SerializeField, Tooltip("Path to the OAuth desktop client secret JSON under UserSettings/.")]
        string _oauthClientSecretPath = "UserSettings/masterserializer-oauth-client-secret.json";

        [SerializeField, Tooltip("Directory where the cached OAuth token is stored.")]
        string _oauthTokenStoreDirectory = "UserSettings/masterserializer-oauth-token";

        [SerializeField, Tooltip("Asset path where the built MasterMemory binary is written.")]
        string _targetAssetPath = "Assets/MasterData/MasterData.bytes";

        [SerializeField, Tooltip("Runtime settings asset that defines the Addressable address.")]
        MasterDataRuntimeSettings? _runtimeSettings;

        public MasterStoreKind StoreKind => _storeKind;

        public string CsvRootDirectory => _csvRootDirectory;

        public string SchemaManifestPath => _schemaManifestPath;

        public string MasterDataVersion => _masterDataVersion;

        public string DriveRootFolderId => _driveRootFolderId;

        public IReadOnlyList<MasterNamespaceEntry> Namespaces => _namespaces;

        public string OAuthClientSecretPath => _oauthClientSecretPath;

        public string OAuthTokenStoreDirectory => _oauthTokenStoreDirectory;

        public string TargetAssetPath => _targetAssetPath;

        public string Address =>
            _runtimeSettings != null
                ? _runtimeSettings.Address
                : throw new InvalidOperationException("Runtime Settings is not assigned.");

        internal void SetNamespaceSpreadsheetId(string namespaceName, string spreadsheetId)
        {
            foreach (var entry in _namespaces)
            {
                if (entry.NamespaceName == namespaceName)
                {
                    entry.SetSpreadsheetId(spreadsheetId);
                    return;
                }
            }

            throw new ArgumentException($"Namespace '{namespaceName}' was not found.", nameof(namespaceName));
        }
    }
}
