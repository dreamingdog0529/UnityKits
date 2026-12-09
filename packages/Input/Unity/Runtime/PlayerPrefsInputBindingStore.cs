using System;
using UnityEngine;

namespace UnityKits.Input
{
    public sealed class PlayerPrefsInputBindingStore : IInputBindingStore
    {
        public const string DefaultKey = "UnityKits.Input.BindingOverrides";

        private readonly string _key;

        public PlayerPrefsInputBindingStore()
            : this(DefaultKey) { }

        public PlayerPrefsInputBindingStore(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("キーが空または空白のみです。", nameof(key));

            _key = key;
        }

        public string? LoadOverridesJson()
        {
            return PlayerPrefs.HasKey(_key) ? PlayerPrefs.GetString(_key) : null;
        }

        public void SaveOverridesJson(string overridesJson)
        {
            if (overridesJson is null)
                throw new ArgumentNullException(nameof(overridesJson));

            PlayerPrefs.SetString(_key, overridesJson);
            PlayerPrefs.Save();
        }

        public void Clear()
        {
            PlayerPrefs.DeleteKey(_key);
            PlayerPrefs.Save();
        }
    }
}
