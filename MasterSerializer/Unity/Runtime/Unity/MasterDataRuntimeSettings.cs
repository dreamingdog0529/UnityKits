using UnityEngine;

namespace UnityKits.MasterSerializer.Unity
{
    [CreateAssetMenu(fileName = "MasterDataRuntimeSettings", menuName = "MasterSerializer/Runtime Settings")]
    public sealed class MasterDataRuntimeSettings : ScriptableObject
    {
        [SerializeField]
        private string _address = "MasterData";

        public string Address => _address;

        public string Key => _address;
    }
}
