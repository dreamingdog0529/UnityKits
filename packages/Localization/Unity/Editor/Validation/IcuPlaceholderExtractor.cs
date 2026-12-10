using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Jeffijoe.MessageFormat;
using Jeffijoe.MessageFormat.Formatting;
using Jeffijoe.MessageFormat.Parsing;

namespace UnityKits.Localization.Editor
{
    public sealed class IcuParseResult
    {
        private IcuParseResult(bool isValid, string? errorMessage, IReadOnlyList<string> placeholders)
        {
            IsValid = isValid;
            ErrorMessage = errorMessage;
            Placeholders = placeholders;
        }

        public bool IsValid { get; }

        public string? ErrorMessage { get; }

        public IReadOnlyList<string> Placeholders { get; }

        public static IcuParseResult Success(IReadOnlyList<string> placeholders)
        {
            return new IcuParseResult(true, null, placeholders);
        }

        public static IcuParseResult Failure(string errorMessage)
        {
            return new IcuParseResult(false, errorMessage, Array.Empty<string>());
        }
    }

    public static class IcuPlaceholderExtractor
    {
        private const int MaxNestingDepth = 32;

        private sealed class BlockArgumentParser : BaseFormatter
        {
            public ParsedArguments ParseBlockArguments(FormatterRequest request)
            {
                return ParseArguments(request);
            }
        }

        private static readonly PatternParser _patternParser = new();
        private static readonly FormatterLibrary _formatterLibrary = new();
        private static readonly BlockArgumentParser _blockArgumentParser = new();

        public static IcuParseResult Parse(string? pattern)
        {
            if (string.IsNullOrEmpty(pattern))
            {
                return IcuParseResult.Success(Array.Empty<string>());
            }

            var placeholders = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                ParseRecursive(pattern, placeholders, depth: 0);
            }
            catch (Exception ex)
            {
                return IcuParseResult.Failure(ex.Message);
            }

            var sorted = new List<string>(placeholders);
            sorted.Sort(StringComparer.Ordinal);
            return IcuParseResult.Success(sorted);
        }

        private static void ParseRecursive(string pattern, HashSet<string> placeholders, int depth)
        {
            if (depth > MaxNestingDepth)
            {
                throw new MessageFormatterException(
                    $"ICU pattern exceeded maximum nesting depth of {MaxNestingDepth}."
                );
            }

            var requests = _patternParser.Parse(new StringBuilder(pattern));
            foreach (var request in requests)
            {
                if (!string.IsNullOrWhiteSpace(request.Variable))
                {
                    placeholders.Add(request.Variable);
                }

                if (string.IsNullOrEmpty(request.FormatterName))
                {
                    continue;
                }

                _formatterLibrary.GetFormatter(request);

                if (IsBlockFormatter(request.FormatterName))
                {
                    ValidateAndRecurseBlockFormatter(request, placeholders, depth);
                }
            }
        }

        private static bool IsBlockFormatter(string formatterName)
        {
            return string.Equals(formatterName, "plural", StringComparison.Ordinal)
                || string.Equals(formatterName, "select", StringComparison.Ordinal)
                || string.Equals(formatterName, "selectordinal", StringComparison.Ordinal);
        }

        private static void ValidateAndRecurseBlockFormatter(
            FormatterRequest request,
            HashSet<string> placeholders,
            int depth
        )
        {
            var parsed = _blockArgumentParser.ParseBlockArguments(request);

            if (
                string.Equals(request.FormatterName, "plural", StringComparison.Ordinal)
                || string.Equals(request.FormatterName, "selectordinal", StringComparison.Ordinal)
            )
            {
                foreach (var extension in parsed.Extensions)
                {
                    if (
                        string.Equals(extension.Extension, "offset", StringComparison.Ordinal)
                        && !double.TryParse(extension.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out _)
                    )
                    {
                        throw new MessageFormatterException(
                            $"Invalid plural offset '{extension.Value}' for variable '{request.Variable}'."
                        );
                    }
                }
            }

            var hasOther = false;
            var blockCount = 0;

            foreach (var block in parsed.KeyedBlocks)
            {
                blockCount++;
                if (string.Equals(block.Key, "other", StringComparison.Ordinal))
                {
                    hasOther = true;
                }

                if (!string.IsNullOrEmpty(block.BlockText))
                {
                    ParseRecursive(block.BlockText, placeholders, depth + 1);
                }
            }

            if (blockCount == 0 || !hasOther)
            {
                throw new MessageFormatterException(
                    $"Missing required 'other' branch in '{request.FormatterName}' block for variable '{request.Variable}'."
                );
            }
        }
    }
}
