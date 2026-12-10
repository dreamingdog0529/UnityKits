using System;
using System.Collections.Generic;
using System.Text;

namespace UnityKits.Localization.Editor
{
    public static class KeyIdentifierSanitizer
    {
        private static readonly HashSet<string> _reservedKeywords = new(StringComparer.Ordinal)
        {
            "abstract",
            "as",
            "base",
            "bool",
            "break",
            "byte",
            "case",
            "catch",
            "char",
            "checked",
            "class",
            "const",
            "continue",
            "decimal",
            "default",
            "delegate",
            "do",
            "double",
            "else",
            "enum",
            "event",
            "explicit",
            "extern",
            "false",
            "finally",
            "fixed",
            "float",
            "for",
            "foreach",
            "goto",
            "if",
            "implicit",
            "in",
            "int",
            "interface",
            "internal",
            "is",
            "lock",
            "long",
            "namespace",
            "new",
            "null",
            "object",
            "operator",
            "out",
            "override",
            "params",
            "private",
            "protected",
            "public",
            "readonly",
            "ref",
            "return",
            "sbyte",
            "sealed",
            "short",
            "sizeof",
            "stackalloc",
            "static",
            "string",
            "struct",
            "switch",
            "this",
            "throw",
            "true",
            "try",
            "typeof",
            "uint",
            "ulong",
            "unchecked",
            "unsafe",
            "ushort",
            "using",
            "virtual",
            "void",
            "volatile",
            "while",
        };

        public static bool IsReservedKeyword(string? identifier)
        {
            return !string.IsNullOrEmpty(identifier) && _reservedKeywords.Contains(identifier);
        }

        public static string[] SplitDotSegments(string? key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return Array.Empty<string>();
            }

            var rawParts = key.Split('.');
            var result = new string[rawParts.Length];
            for (var i = 0; i < rawParts.Length; i++)
            {
                result[i] = rawParts[i].Trim();
            }

            return result;
        }

        public static string SanitizeIdentifier(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            var trimmed = raw.Trim();
            if (_reservedKeywords.Contains(trimmed))
            {
                return "@" + trimmed;
            }

            var builder = new StringBuilder(trimmed.Length + 1);
            var startNewWord = true;

            for (var i = 0; i < trimmed.Length; i++)
            {
                var c = trimmed[i];
                if (char.IsLetterOrDigit(c))
                {
                    if (startNewWord && char.IsLetter(c))
                    {
                        builder.Append(char.ToUpperInvariant(c));
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    startNewWord = false;
                }
                else
                {
                    startNewWord = true;
                }
            }

            if (builder.Length == 0)
            {
                return string.Empty;
            }

            if (char.IsDigit(builder[0]))
            {
                builder.Insert(0, '_');
            }

            var identifier = builder.ToString();
            if (_reservedKeywords.Contains(identifier))
            {
                return "@" + identifier;
            }

            return identifier;
        }

        public static string SanitizeNamespace(string? rawNamespace)
        {
            if (string.IsNullOrWhiteSpace(rawNamespace))
            {
                return string.Empty;
            }

            var segments = SplitDotSegments(rawNamespace);
            var sanitized = new List<string>(segments.Length);
            for (var i = 0; i < segments.Length; i++)
            {
                var identifier = SanitizeIdentifier(segments[i]);
                if (!string.IsNullOrEmpty(identifier))
                {
                    sanitized.Add(identifier);
                }
            }

            return string.Join(".", sanitized);
        }
    }
}
