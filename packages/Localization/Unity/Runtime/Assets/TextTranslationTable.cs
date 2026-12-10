using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Localization
{
    [Serializable]
    public sealed class TextTranslationEntry
    {
        [SerializeField]
        private string _key = string.Empty;

        [SerializeField]
        [TextArea(1, 5)]
        private string _text = string.Empty;

        public TextTranslationEntry() { }

        public TextTranslationEntry(string key, string text)
        {
            _key = key ?? string.Empty;
            _text = text ?? string.Empty;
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
    }

    [CreateAssetMenu(
        fileName = "NewTextTranslationTable",
        menuName = "UnityKits/Localization/Text Translation Table",
        order = 20
    )]
    public sealed class TextTranslationTable : ScriptableObject
    {
        [SerializeField]
        private string _tableId = string.Empty;

        [SerializeField]
        private TextSourceTable? _sourceTable;

        [SerializeField]
        private string _localeCode = "en";

        [SerializeField]
        private List<TextTranslationEntry> _entries = new();

        public string TableId
        {
            get => _tableId;
            set => _tableId = value ?? string.Empty;
        }

        public TextSourceTable? SourceTable
        {
            get => _sourceTable;
            set => _sourceTable = value;
        }

        public string ResolvedTableId
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(_tableId))
                {
                    return _tableId.Trim();
                }

                if (_sourceTable != null)
                {
                    return _sourceTable.ResolvedTableId;
                }

                return name;
            }
        }

        public string LocaleCode
        {
            get => _localeCode;
            set => _localeCode = value ?? string.Empty;
        }

        public List<TextTranslationEntry> Entries => _entries;
    }
}
