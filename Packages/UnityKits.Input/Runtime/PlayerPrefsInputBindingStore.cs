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
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("キーが空です。", nameof(key));

            _key = key;
        }

        public string? Load()
        {
            return PlayerPrefs.HasKey(_key) ? PlayerPrefs.GetString(_key) : null;
        }

        public void Save(string json)
        {
            if (json == null)
                throw new ArgumentNullException(nameof(json));

            PlayerPrefs.SetString(_key, json);
            PlayerPrefs.Save();
        }

        public void Clear()
        {
            PlayerPrefs.DeleteKey(_key);
            PlayerPrefs.Save();
        }
    }
}
