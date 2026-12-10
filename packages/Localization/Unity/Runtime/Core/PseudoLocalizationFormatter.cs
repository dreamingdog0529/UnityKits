using System;
using System.Collections.Generic;
using System.Text;

namespace UnityKits.Localization
{
    public sealed class PseudoLocalizationFormatter : IMessageFormatter
    {
        private const string PaddingGlyph = "~";
        private const int ExpansionDivisor = 3;

        private readonly IMessageFormatter _inner;

        public PseudoLocalizationFormatter(IMessageFormatter inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        public string Format(LocaleCode locale, string pattern, IReadOnlyDictionary<string, object?> args)
        {
            var formatted = _inner.Format(locale, pattern, args);
            return Pseudolocalize(formatted);
        }

        public static string Pseudolocalize(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return "[]";
            }

            var extraPadding = Math.Max(1, input.Length / ExpansionDivisor);
            var builder = new StringBuilder(input.Length + extraPadding + 2);
            builder.Append('[');

            for (var i = 0; i < input.Length; i++)
            {
                builder.Append(MapChar(input[i]));
            }

            for (var i = 0; i < extraPadding; i++)
            {
                builder.Append(PaddingGlyph);
            }

            builder.Append(']');
            return builder.ToString();
        }

        private static char MapChar(char c)
        {
            return c switch
            {
                'a' => 'á',
                'b' => 'ƀ',
                'c' => 'ç',
                'd' => 'ď',
                'e' => 'é',
                'f' => 'ƒ',
                'g' => 'ğ',
                'h' => 'ĥ',
                'i' => 'í',
                'j' => 'ĵ',
                'k' => 'ķ',
                'l' => 'ĺ',
                'm' => 'ṁ',
                'n' => 'ñ',
                'o' => 'ó',
                'p' => 'þ',
                'q' => 'ǫ',
                'r' => 'ŕ',
                's' => 'š',
                't' => 'ť',
                'u' => 'ú',
                'v' => 'ṽ',
                'w' => 'ŵ',
                'x' => 'ẋ',
                'y' => 'ý',
                'z' => 'ž',
                'A' => 'Á',
                'B' => 'Ɓ',
                'C' => 'Ç',
                'D' => 'Ď',
                'E' => 'É',
                'F' => 'Ƒ',
                'G' => 'Ğ',
                'H' => 'Ĥ',
                'I' => 'Í',
                'J' => 'Ĵ',
                'K' => 'Ķ',
                'L' => 'Ĺ',
                'M' => 'Ṁ',
                'N' => 'Ñ',
                'O' => 'Ó',
                'P' => 'Þ',
                'Q' => 'Ǫ',
                'R' => 'Ŕ',
                'S' => 'Š',
                'T' => 'Ť',
                'U' => 'Ú',
                'V' => 'Ṽ',
                'W' => 'Ŵ',
                'X' => 'Ẋ',
                'Y' => 'Ý',
                'Z' => 'Ž',
                _ => c,
            };
        }
    }
}
