using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Localization
{
    [Serializable]
    public sealed class TextSourceEntry
    {
        [SerializeField]
        private string _key = string.Empty;

        [SerializeField]
        [TextArea(1, 5)]
        private string _text = string.Empty;

        [SerializeField]
        private string _comment = string.Empty;

        public TextSourceEntry() { }

        public TextSourceEntry(string key, string text, string comment = "")
        {
            _key = key ?? string.Empty;
            _text = text ?? string.Empty;
            _comment = comment ?? string.Empty;
        }

        public string Key
        {
            get => _key;
            set => _key = value ?? string.Empty;
        }

        public string Text
        {
            get => _text;
            set => _text = value ?? string.Empty;
        }

        public string Comment
        {
            get => _comment;
            set => _comment = value ?? string.Empty;
        }
    }

    [CreateAssetMenu(
        fileName = "NewTextSourceTable",
        menuName = "UnityKits/Localization/Text Source Table",
        order = 10
    )]
    public sealed class TextSourceTable : ScriptableObject
    {
        [SerializeField]
        private string _tableId = string.Empty;

        [SerializeField]
        private string _sourceLocale = "ja";

        [SerializeField]
        private string _generatedNamespace = string.Empty;

        [SerializeField]
        private string _generatedClassName = string.Empty;

        [SerializeField]
        private string _generatedOutputFolder = string.Empty;

        [SerializeField]
        private List<TextSourceEntry> _entries = new();

        public string TableId
        {
            get => _tableId;
            set => _tableId = value ?? string.Empty;
        }

        public string ResolvedTableId => !string.IsNullOrWhiteSpace(_tableId) ? _tableId.Trim() : name;

        public string SourceLocale
        {
            get => _sourceLocale;
            set => _sourceLocale = value ?? string.Empty;
        }

        public string GeneratedNamespace
        {
            get => _generatedNamespace;
            set => _generatedNamespace = value ?? string.Empty;
        }

        public string GeneratedClassName
        {
            get => _generatedClassName;
            set => _generatedClassName = value ?? string.Empty;
        }

        public string GeneratedOutputFolder
        {
            get => _generatedOutputFolder;
            set => _generatedOutputFolder = value ?? string.Empty;
        }

        public List<TextSourceEntry> Entries => _entries;
    }
}
