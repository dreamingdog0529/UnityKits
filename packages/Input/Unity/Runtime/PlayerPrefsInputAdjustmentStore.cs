using System;

namespace UnityKits.Input
{
    public sealed class PlayerPrefsInputAdjustmentStore : IInputAdjustmentStore
    {
        public const string DefaultKey = "UnityKits.Input.Adjustments";

        private readonly string _key;

        public PlayerPrefsInputAdjustmentStore()
            : this(DefaultKey) { }

        public PlayerPrefsInputAdjustmentStore(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("キーが空または空白のみです。", nameof(key));

            _key = key;
        }

        public InputAdjustmentSnapshot? Load() => null;

        public void Save(InputAdjustmentSnapshot snapshot)
        {
            if (snapshot is null)
                throw new ArgumentNullException(nameof(snapshot));
            _ = _key;
        }

        public void Clear()
        {
            _ = _key;
        }
    }
}
