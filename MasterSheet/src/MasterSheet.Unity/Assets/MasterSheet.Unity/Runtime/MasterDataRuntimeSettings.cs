using UnityEngine;

namespace MasterSheet.Unity
{
    /// <summary>
    /// Holds the Addressable address (the load key for the single global master data binary). Referenced
    /// by both the runtime loader (<see cref="MasterDataInitializer{TDatabase}"/>) and the Editor import
    /// tool (<c>MasterDataImportSettings</c>, which lives in an Editor-only assembly and cannot be
    /// referenced from Runtime code) — sharing this asset between them keeps the address a single source
    /// of truth.
    /// </summary>
    [CreateAssetMenu(
        fileName = "MasterDataRuntimeSettings",
        menuName = "MasterSheet/Runtime Settings"
    )]
    public sealed class MasterDataRuntimeSettings : ScriptableObject
    {
        [SerializeField]
        string _address = "MasterData";

        public string Address => _address;
    }
}
