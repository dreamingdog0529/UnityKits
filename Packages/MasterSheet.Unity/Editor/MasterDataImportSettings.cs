using System.Collections.Generic;
using UnityEngine;
using UnityKits.MasterSheet.Unity;

namespace UnityKits.MasterSheet.Unity.Editor
{
    public enum MasterDataStoreKind
    {
        GoogleSheets,
        Csv,
    }

    [System.Serializable]
    public sealed class MasterNamespaceEntry
    {
        [SerializeField, Tooltip("Namespace key as returned by IMasterTableRegistryProvider.GetRegistriesByNamespace().")]
        string _namespaceName = "";

        [SerializeField, Tooltip("Google Sheets spreadsheet ID for this namespace. Leave empty to have 'Ensure Templates' create one and fill this in.")]
        string _spreadsheetId = "";

        public string NamespaceName => _namespaceName;
        public string SpreadsheetId => _spreadsheetId;

        internal void SetSpreadsheetId(string spreadsheetId) => _spreadsheetId = spreadsheetId;
    }

    [CreateAssetMenu(fileName = "MasterDataImportSettings", menuName = "MasterSheet/Import Settings")]
    public sealed class MasterDataImportSettings : ScriptableObject
    {
        [SerializeField, Tooltip("Which store the master data is read from. The fields below the chosen store are the ones that apply.")]
        MasterDataStoreKind _storeKind = MasterDataStoreKind.GoogleSheets;

        [SerializeField, Tooltip("Project-relative directory that holds one CSV file per master table. Used when the store kind is Csv.")]
        string _csvRootDirectory = "MasterData/csv";

        [SerializeField, Tooltip("Master data version. Spreadsheets are placed under a 'v<version>' folder below the Drive root folder. Used when the store kind is GoogleSheets.")]
        string _masterDataVersion = "1.0.0";

        [SerializeField, Tooltip("ID of the Google Drive folder that owns the versioned master data layout (the part after 'folders/' in the folder URL). Used when the store kind is GoogleSheets.")]
        string _driveRootFolderId = "";

        [SerializeField, Tooltip("Namespace-to-spreadsheet mappings (1 namespace = 1 spreadsheet; each table is a sheet tab). Used when the store kind is GoogleSheets.")]
        MasterNamespaceEntry[] _namespaces = System.Array.Empty<MasterNamespaceEntry>();

        [SerializeField, Tooltip("Path to the OAuth desktop client secret JSON. Keep it under UserSettings/ (gitignored) and never commit it. Used when the store kind is GoogleSheets.")]
        string _oauthClientSecretPath = "UserSettings/mastersheet-oauth-client-secret.json";

        [SerializeField, Tooltip("Directory where the cached OAuth token is stored after the first browser consent. Used when the store kind is GoogleSheets.")]
        string _oauthTokenStoreDirectory = "UserSettings/mastersheet-oauth-token";

        [SerializeField, Tooltip("Asset path the built MasterMemory binary is written to (registered as an Addressable).")]
        string _targetAssetPath = "Assets/MasterData/MasterData.bytes";

        [SerializeField, Tooltip("Runtime settings asset that defines the Addressable address. Shared with the runtime loader so both sides always use the same address.")]
        MasterDataRuntimeSettings? _runtimeSettings;

        public MasterDataStoreKind StoreKind => _storeKind;
        public string CsvRootDirectory => _csvRootDirectory;
        public string MasterDataVersion => _masterDataVersion;
        public string DriveRootFolderId => _driveRootFolderId;
        public IReadOnlyList<MasterNamespaceEntry> Namespaces => _namespaces;
        public string OAuthClientSecretPath => _oauthClientSecretPath;
        public string OAuthTokenStoreDirectory => _oauthTokenStoreDirectory;
        public string TargetAssetPath => _targetAssetPath;

        public string Address => _runtimeSettings != null ? _runtimeSettings.Address : throw new System.InvalidOperationException("Runtime Settings is not assigned.");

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

            throw new System.ArgumentException($"Namespace '{namespaceName}' was not found.", nameof(namespaceName));
        }
    }
}
