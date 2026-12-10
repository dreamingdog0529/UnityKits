using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.TextCore.Text;

namespace UnityKits.Localization
{
    [Serializable]
    public sealed class LocaleDefinition
    {
        [SerializeField]
        private string _code = string.Empty;

        [SerializeField]
        private string _displayName = string.Empty;

        [SerializeField]
        private string _explicitFallbackCode = string.Empty;

        public LocaleDefinition() { }

        public LocaleDefinition(string code, string displayName = "", string explicitFallbackCode = "")
        {
            _code = code ?? string.Empty;
            _displayName = displayName ?? string.Empty;
            _explicitFallbackCode = explicitFallbackCode ?? string.Empty;
        }

        public string Code
        {
            get => _code;
            set => _code = value ?? string.Empty;
        }

        public string DisplayName
        {
            get => _displayName;
            set => _displayName = value ?? string.Empty;
        }

        public string ExplicitFallbackCode
        {
            get => _explicitFallbackCode;
            set => _explicitFallbackCode = value ?? string.Empty;
        }
    }

    [Serializable]
    public sealed class LocaleFontEntry
    {
        [SerializeField]
        private string _localeCode = string.Empty;

        [SerializeField]
        private FontAsset? _fontAsset;

        [SerializeField]
        private Font? _font;

        [SerializeField]
        private List<FontAsset> _fallbackFontAssets = new();

        public LocaleFontEntry() { }

        public LocaleFontEntry(
            string localeCode,
            FontAsset? fontAsset = null,
            Font? font = null,
            IEnumerable<FontAsset>? fallbackFontAssets = null
        )
        {
            _localeCode = localeCode ?? string.Empty;
            _fontAsset = fontAsset;
            _font = font;
            if (fallbackFontAssets is not null)
            {
                _fallbackFontAssets = new List<FontAsset>(fallbackFontAssets);
            }
        }

        public string LocaleCode
        {
            get => _localeCode;
            set => _localeCode = value ?? string.Empty;
        }

        public FontAsset? FontAsset
        {
            get => _fontAsset;
            set => _fontAsset = value;
        }

        public Font? Font
        {
            get => _font;
            set => _font = value;
        }

        public List<FontAsset> FallbackFontAssets => _fallbackFontAssets;

        public bool HasAnyFont
        {
            get
            {
                if (_fontAsset != null || _font != null)
                {
                    return true;
                }

                for (var i = 0; i < _fallbackFontAssets.Count; i++)
                {
                    if (_fallbackFontAssets[i] != null)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public ResolvedFont ToResolvedFont(LocaleCode matchedLocale)
        {
            var validFallbacks = new List<FontAsset>();
            for (var i = 0; i < _fallbackFontAssets.Count; i++)
            {
                var candidate = _fallbackFontAssets[i];
                if (candidate != null)
                {
                    validFallbacks.Add(candidate);
                }
            }

            return new ResolvedFont(matchedLocale, _fontAsset, _font, validFallbacks);
        }
    }

    [CreateAssetMenu(
        fileName = "LocalizationSettings",
        menuName = "UnityKits/Localization/Localization Settings",
        order = 0
    )]
    public sealed class LocalizationSettings : ScriptableObject
    {
        [SerializeField]
        private List<LocaleDefinition> _supportedLocales = new();

        [SerializeField]
        private string _defaultLocale = "ja";

        [SerializeField]
        private string _fallbackLocale = "en";

        [SerializeField]
        private MissingKeyBehavior _missingKeyBehavior = MissingKeyBehavior.FallbackToSource;

        [SerializeField]
        private bool _logMissingKeyWarning = true;

        [SerializeField]
        private LocaleFontEntry _defaultFont = new();

        [SerializeField]
        private List<LocaleFontEntry> _localeFonts = new();

        [SerializeField]
        private string _defaultGeneratedNamespace = "Localization.Generated";

        [SerializeField]
        private string _defaultGeneratedOutputFolder = "Assets/Localization/Generated";

        [SerializeField]
        private bool _autoGenerateKeysOnImport = true;

        [SerializeField]
        private bool _skipCodeGenWhenKeysUnchanged = true;

        public List<LocaleDefinition> SupportedLocales => _supportedLocales;

        public string DefaultLocale
        {
            get => _defaultLocale;
            set => _defaultLocale = value ?? string.Empty;
        }

        public string FallbackLocale
        {
            get => _fallbackLocale;
            set => _fallbackLocale = value ?? string.Empty;
        }

        public MissingKeyBehavior MissingKeyBehavior
        {
            get => _missingKeyBehavior;
            set => _missingKeyBehavior = value;
        }

        public bool LogMissingKeyWarning
        {
            get => _logMissingKeyWarning;
            set => _logMissingKeyWarning = value;
        }

        public LocaleFontEntry DefaultFont
        {
            get => _defaultFont;
            set => _defaultFont = value ?? new LocaleFontEntry();
        }

        public List<LocaleFontEntry> LocaleFonts => _localeFonts;

        public string DefaultGeneratedNamespace
        {
            get => _defaultGeneratedNamespace;
            set => _defaultGeneratedNamespace = value ?? string.Empty;
        }

        public string DefaultGeneratedOutputFolder
        {
            get => _defaultGeneratedOutputFolder;
            set => _defaultGeneratedOutputFolder = value ?? string.Empty;
        }

        public bool AutoGenerateKeysOnImport
        {
            get => _autoGenerateKeysOnImport;
            set => _autoGenerateKeysOnImport = value;
        }

        public bool SkipCodeGenWhenKeysUnchanged
        {
            get => _skipCodeGenWhenKeysUnchanged;
            set => _skipCodeGenWhenKeysUnchanged = value;
        }
    }
}
