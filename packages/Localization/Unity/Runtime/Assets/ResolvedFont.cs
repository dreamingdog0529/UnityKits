using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace UnityKits.Localization
{
    public readonly struct ResolvedFont : IEquatable<ResolvedFont>
    {
        private static readonly IReadOnlyList<FontAsset> _emptyFallbacks = Array.Empty<FontAsset>();

        private readonly IReadOnlyList<FontAsset>? _fallbackFontAssets;

        public ResolvedFont(
            LocaleCode matchedLocale,
            FontAsset? fontAsset,
            Font? font,
            IReadOnlyList<FontAsset>? fallbackFontAssets = null
        )
        {
            MatchedLocale = matchedLocale;
            FontAsset = fontAsset;
            Font = font;
            _fallbackFontAssets = fallbackFontAssets;
        }

        public LocaleCode MatchedLocale { get; }

        public FontAsset? FontAsset { get; }

        public Font? Font { get; }

        public IReadOnlyList<FontAsset> FallbackFontAssets => _fallbackFontAssets ?? _emptyFallbacks;

        public bool HasFont
        {
            get
            {
                if (FontAsset != null || Font != null)
                {
                    return true;
                }

                var fallbacks = FallbackFontAssets;
                for (var i = 0; i < fallbacks.Count; i++)
                {
                    if (fallbacks[i] != null)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public bool TryGetFontDefinition(out FontDefinition fontDefinition)
        {
            if (FontAsset != null)
            {
                fontDefinition = FontDefinition.FromSDFFont(FontAsset);
                return true;
            }

            if (Font != null)
            {
                fontDefinition = FontDefinition.FromFont(Font);
                return true;
            }

            var fallbacks = FallbackFontAssets;
            for (var i = 0; i < fallbacks.Count; i++)
            {
                var candidate = fallbacks[i];
                if (candidate != null)
                {
                    fontDefinition = FontDefinition.FromSDFFont(candidate);
                    return true;
                }
            }

            fontDefinition = default;
            return false;
        }

        public bool Equals(ResolvedFont other)
        {
            return MatchedLocale == other.MatchedLocale
                && ReferenceEquals(FontAsset, other.FontAsset)
                && ReferenceEquals(Font, other.Font)
                && FallbacksEqual(FallbackFontAssets, other.FallbackFontAssets);
        }

        public override bool Equals(object? obj)
        {
            return obj is ResolvedFont other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(MatchedLocale, FontAsset, Font, FallbackFontAssets.Count);
        }

        public static bool operator ==(ResolvedFont left, ResolvedFont right) => left.Equals(right);

        public static bool operator !=(ResolvedFont left, ResolvedFont right) => !left.Equals(right);

        private static bool FallbacksEqual(IReadOnlyList<FontAsset> left, IReadOnlyList<FontAsset> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            for (var i = 0; i < left.Count; i++)
            {
                if (!ReferenceEquals(left[i], right[i]))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
