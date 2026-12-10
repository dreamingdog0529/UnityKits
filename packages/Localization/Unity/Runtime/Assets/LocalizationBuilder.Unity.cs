using System;
using System.Collections.Generic;

namespace UnityKits.Localization
{
    public sealed partial class LocalizationBuilder
    {
        private Dictionary<string, LocaleFontEntry>? _unityFonts;
        private bool _useResourcesDefaultLoader;

        internal LocalizationBuilder(LocalizationSettings settings)
            : this(CreateOptionsAndFontMap(settings, out var fontMap))
        {
            _unityFonts = fontMap;
            _useResourcesDefaultLoader = true;
        }

        partial void ResolveDefaultLoader(ref ITextTableDataLoader? loader)
        {
            if (_useResourcesDefaultLoader)
            {
                loader = new UnityTextTableLoaderAdapter(new ResourcesTextTableLoader(), ownsInner: false);
            }
        }

        partial void ResolveDefaultLogHandlers(ref Action<string>? logWarning, ref Action<string, Exception?>? logError)
        {
            if (_useResourcesDefaultLoader)
            {
                logWarning ??= DefaultUnityLogWarning;
                logError ??= DefaultUnityLogError;
            }
        }

        partial void OnBuilt(LocalizationService service)
        {
            if (_unityFonts is not null)
            {
                service.SetUnityFonts(_unityFonts);
            }
        }

        private static void DefaultUnityLogWarning(string message)
        {
            UnityEngine.Debug.LogWarning(message);
        }

        private static void DefaultUnityLogError(string message, Exception? exception)
        {
            if (exception is not null)
            {
                UnityEngine.Debug.LogError($"{message}\n{exception}");
            }
            else
            {
                UnityEngine.Debug.LogError(message);
            }
        }

        public LocalizationBuilder WithLoader(ITextTableLoader loader)
        {
            return WithLoader(loader, ownsLoader: false);
        }

        internal LocalizationBuilder WithLoader(ITextTableLoader loader, bool ownsLoader)
        {
            if (loader is null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            return WithLoader(new UnityTextTableLoaderAdapter(loader, ownsLoader), ownsLoader);
        }

        public LocalizationBuilder WithDirectCatalog(TextTableCatalog catalog)
        {
            return WithLoader(new DirectTextTableLoader(catalog), ownsLoader: false);
        }

        public LocalizationBuilder WithResources(string basePath = "Localization")
        {
            return WithLoader(new ResourcesTextTableLoader(basePath), ownsLoader: false);
        }

        private static LocalizationOptions CreateOptionsAndFontMap(
            LocalizationSettings settings,
            out Dictionary<string, LocaleFontEntry> fontMap
        )
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            var options = new LocalizationOptions
            {
                DefaultLocale = settings.DefaultLocale,
                FallbackLocale = settings.FallbackLocale,
                MissingKeyBehavior = settings.MissingKeyBehavior,
                LogMissingKeyWarning = settings.LogMissingKeyWarning,
            };

            for (var i = 0; i < settings.SupportedLocales.Count; i++)
            {
                var def = settings.SupportedLocales[i];
                if (def is null)
                {
                    continue;
                }

                options.SupportedLocales.Add(new LocaleOption(def.Code, def.DisplayName, def.ExplicitFallbackCode));
            }

            fontMap = new Dictionary<string, LocaleFontEntry>(StringComparer.Ordinal);
            for (var i = 0; i < settings.LocaleFonts.Count; i++)
            {
                var entry = settings.LocaleFonts[i];
                if (entry is null || !entry.HasAnyFont || !LocaleCode.TryParse(entry.LocaleCode, out var fontLocale))
                {
                    continue;
                }

                var fontId = $"locale:{fontLocale.Value}";
                options.LocaleFontIds[fontLocale.Value] = fontId;
                fontMap[fontId] = entry;
            }

            if (settings.DefaultFont is not null && settings.DefaultFont.HasAnyFont)
            {
                const string defaultFontId = "__default__";
                options.DefaultFontId = defaultFontId;
                fontMap[defaultFontId] = settings.DefaultFont;
            }

            return options;
        }
    }
}
