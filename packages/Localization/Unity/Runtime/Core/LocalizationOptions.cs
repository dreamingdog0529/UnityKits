using System;
using System.Collections.Generic;

namespace UnityKits.Localization
{
    public sealed class LocaleOption
    {
        public LocaleOption(string code, string displayName = "", string explicitFallbackCode = "")
        {
            Code = code ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
            ExplicitFallbackCode = explicitFallbackCode ?? string.Empty;
        }

        public string Code { get; }

        public string DisplayName { get; }

        public string ExplicitFallbackCode { get; }
    }

    public sealed class LocalizationOptions
    {
        private readonly List<LocaleOption> _supportedLocales = new();
        private readonly Dictionary<string, string> _localeFontIds = new(StringComparer.OrdinalIgnoreCase);

        public IList<LocaleOption> SupportedLocales => _supportedLocales;

        public string DefaultLocale { get; set; } = "ja";

        public string FallbackLocale { get; set; } = "en";

        public MissingKeyBehavior MissingKeyBehavior { get; set; } = MissingKeyBehavior.FallbackToSource;

        public bool LogMissingKeyWarning { get; set; } = true;

        public string? DefaultFontId { get; set; }

        public IDictionary<string, string> LocaleFontIds => _localeFontIds;
    }
}
