using MasterSheet.Unity;
using UnityEngine;

namespace MasterSheet.Unity.Editor.Csv
{
    [CreateAssetMenu(
        fileName = "CsvMasterDataImportSettings",
        menuName = "MasterSheet/CSV Import Settings"
    )]
    public sealed class CsvMasterDataImportSettings : ScriptableObject
    {
        [
            SerializeField,
            Tooltip("Project-relative directory that holds one CSV file per master table.")
        ]
        string _csvRootDirectory = "MasterData/csv";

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
        MasterDataRuntimeSettings? _runtimeSettings;

        public string CsvRootDirectory => _csvRootDirectory;
        public string TargetAssetPath => _targetAssetPath;

        public string Address =>
            _runtimeSettings != null
                ? _runtimeSettings.Address
                : throw new System.InvalidOperationException("Runtime Settings is not assigned.");
    }
}
