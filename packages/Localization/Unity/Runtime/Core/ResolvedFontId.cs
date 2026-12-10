using System;

namespace UnityKits.Localization
{
    public readonly struct ResolvedFontId : IEquatable<ResolvedFontId>
    {
        public ResolvedFontId(LocaleCode matchedLocale, string fontId)
        {
            MatchedLocale = matchedLocale;
            FontId = fontId ?? string.Empty;
        }

        public LocaleCode MatchedLocale { get; }

        public string FontId { get; }

        public bool HasFont => !string.IsNullOrEmpty(FontId);

        public bool Equals(ResolvedFontId other)
        {
            return MatchedLocale == other.MatchedLocale
                && string.Equals(FontId, other.FontId, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj)
        {
            return obj is ResolvedFontId other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(MatchedLocale, StringComparer.Ordinal.GetHashCode(FontId ?? string.Empty));
        }

        public static bool operator ==(ResolvedFontId left, ResolvedFontId right) => left.Equals(right);

        public static bool operator !=(ResolvedFontId left, ResolvedFontId right) => !left.Equals(right);

        public override string ToString()
        {
            return HasFont ? $"{MatchedLocale}:{FontId}" : string.Empty;
        }
    }
}
