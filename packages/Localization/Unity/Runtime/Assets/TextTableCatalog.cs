using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Localization
{
    [CreateAssetMenu(fileName = "TextTableCatalog", menuName = "UnityKits/Localization/Text Table Catalog", order = 30)]
    public sealed class TextTableCatalog : ScriptableObject
    {
        [SerializeField]
        private List<TextSourceTable> _sourceTables = new();

        [SerializeField]
        private List<TextTranslationTable> _translationTables = new();

        public List<TextSourceTable> SourceTables => _sourceTables;

        public List<TextTranslationTable> TranslationTables => _translationTables;
    }
}
