using System;
using System.Collections.Generic;

namespace UnityKits.Localization
{
    public interface IUnityFontResolver
    {
        bool TryGetFont(out ResolvedFont font);

        bool TryGetFont(LocaleCode locale, out ResolvedFont font);
    }

    public sealed partial class LocalizationService : IUnityFontResolver
    {
        private Dictionary<string, LocaleFontEntry>? _unityFonts;
        private Dictionary<LocaleCode, (bool Found, ResolvedFont Font)>? _unityFontCache;

        public static LocalizationBuilder Create(LocalizationSettings settings)
        {
            return new LocalizationBuilder(settings);
        }

        internal void SetUnityFonts(Dictionary<string, LocaleFontEntry> unityFonts)
        {
            lock (_stateLock)
            {
                _unityFonts = unityFonts;
                _unityFontCache = new Dictionary<LocaleCode, (bool Found, ResolvedFont Font)>();
            }
        }

        public bool TryGetFont(out ResolvedFont font)
        {
            return TryGetFont(CurrentLocale, out font);
        }

        public bool TryGetFont(LocaleCode locale, out ResolvedFont font)
        {
            lock (_stateLock)
            {
                if (_unityFonts is null)
                {
                    font = default;
                    return false;
                }

                if (_unityFontCache is not null && _unityFontCache.TryGetValue(locale, out var cached))
                {
                    font = cached.Font;
                    return cached.Found;
                }
            }

            (bool Found, ResolvedFont Font) resolved = default;
            if (
                TryGetFontId(locale, out var resolvedId)
                && _unityFonts is not null
                && _unityFonts.TryGetValue(resolvedId.FontId, out var entry)
                && entry.HasAnyFont
            )
            {
                resolved = (true, entry.ToResolvedFont(resolvedId.MatchedLocale));
            }

            lock (_stateLock)
            {
                if (_unityFontCache is not null)
                {
                    _unityFontCache[locale] = resolved;
                }
            }

            font = resolved.Font;
            return resolved.Found;
        }
    }

    public static class LocalizerUnityFontExtensions
    {
        public static bool TryGetFont(this ILocalizer localizer, out ResolvedFont font)
        {
            if (localizer is null)
            {
                throw new ArgumentNullException(nameof(localizer));
            }

            if (localizer is IUnityFontResolver resolver)
            {
                return resolver.TryGetFont(out font);
            }

            font = default;
            return false;
        }

        public static bool TryGetFont(this ILocalizer localizer, LocaleCode locale, out ResolvedFont font)
        {
            if (localizer is null)
            {
                throw new ArgumentNullException(nameof(localizer));
            }

            if (localizer is IUnityFontResolver resolver)
            {
                return resolver.TryGetFont(locale, out font);
            }

            font = default;
            return false;
        }
    }
}
