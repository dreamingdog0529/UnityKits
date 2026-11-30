using System.Collections.Generic;
using MasterSheet.Unity;
using UnityEngine;

namespace MasterSheet.Unity.Editor
{
    [System.Serializable]
    public sealed class MasterNamespaceEntry
    {
        [
            SerializeField,
            Tooltip(
                "Namespace key as returned by IMasterTableRegistryProvider.GetRegistriesByNamespace()."
            )
        ]
        string _namespaceName = "";

        [
            SerializeField,
            Tooltip(
                "Google Sheets spreadsheet ID for this namespace. Leave empty to have 'Sync Namespace Spreadsheets' create one and fill this in."
            )
        ]
        string _spreadsheetId = "";

        public string NamespaceName => _namespaceName;
        public string SpreadsheetId => _spreadsheetId;

        internal void SetSpreadsheetId(string spreadsheetId) => _spreadsheetId = spreadsheetId;
    }

    /// <summary>
    /// Import settings. The fields here are not secret and may be committed, but the client secret file
    /// that <see cref="OAuthClientSecretPath"/> points to must live under UserSettings/ (gitignored) and
    /// never be committed. Service accounts have no Drive storage of their own, so authentication uses an
    /// OAuth desktop client's browser consent flow as a real user (consent is required once; the token is
    /// cached and reused afterward).
    /// </summary>
    [CreateAssetMenu(
        fileName = "GoogleSheetsMasterDataImportSettings",
        menuName = "MasterSheet/Google Sheets Import Settings"
    )]
    public sealed class MasterDataImportSettings : ScriptableObject
    {
        [
            SerializeField,
            Tooltip(
                "Master data version. Spreadsheets are placed under a 'v<version>' folder below the Drive root folder."
            )
        ]
        string _masterDataVersion = "1.0.0";

        [
            SerializeField,
            Tooltip(
                "ID of the Google Drive folder that owns the versioned master data layout (the part after 'folders/' in the folder URL)."
            )
        ]
        string _driveRootFolderId = "";

        [
            SerializeField,
            Tooltip(
                "Namespace-to-spreadsheet mappings (1 namespace = 1 spreadsheet; each table is a sheet tab)."
            )
        ]
        MasterNamespaceEntry[] _namespaces = System.Array.Empty<MasterNamespaceEntry>();

        [
            SerializeField,
            Tooltip(
                "Asset path the built MasterMemory binary is written to (registered as an Addressable)."
            )
        ]
        string _targetAssetPath = "Assets/MasterData/MasterData.bytes";

        [
            SerializeField,
            Tooltip(
                "Runtime settings asset that defines the Addressable address. Shared with the runtime loader so both sides always use the same address."
            )
        ]
        MasterDataRuntimeSettings _runtimeSettings;

        [
            SerializeField,
            Tooltip(
                "Path to the OAuth desktop client secret JSON. Keep it under UserSettings/ (gitignored) and never commit it."
            )
        ]
        string _oauthClientSecretPath = "UserSettings/mastersheet-oauth-client-secret.json";

        [
            SerializeField,
            Tooltip(
                "Directory where the cached OAuth token is stored after the first browser consent."
            )
        ]
        string _oauthTokenStoreDirectory = "UserSettings/mastersheet-oauth-token";

        public string MasterDataVersion => _masterDataVersion;
        public string DriveRootFolderId => _driveRootFolderId;
        public IReadOnlyList<MasterNamespaceEntry> Namespaces => _namespaces;
        public string TargetAssetPath => _targetAssetPath;

        public string Address =>
            _runtimeSettings != null
                ? _runtimeSettings.Address
                : throw new System.InvalidOperationException("Runtime Settings is not assigned.");

        public string OAuthClientSecretPath => _oauthClientSecretPath;
        public string OAuthTokenStoreDirectory => _oauthTokenStoreDirectory;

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

            throw new System.ArgumentException(
                $"Namespace '{namespaceName}' was not found.",
                nameof(namespaceName)
            );
        }
    }
}
