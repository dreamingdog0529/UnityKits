using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Jeffijoe.MessageFormat;

namespace UnityKits.Localization
{
    public sealed class IcuMessageFormatter : IMessageFormatter
    {
        private readonly ConcurrentDictionary<LocaleCode, MessageFormatter> _formatters = new();
        private readonly Action<string, Exception>? _onFormatError;

        public IcuMessageFormatter(Action<string, Exception>? onFormatError = null)
        {
            _onFormatError = onFormatError;
        }

        public static bool NeedsFormatting(string? pattern)
        {
            if (string.IsNullOrEmpty(pattern))
            {
                return false;
            }

            for (var i = 0; i < pattern.Length; i++)
            {
                var c = pattern[i];
                if (c == '{' || c == '}' || c == '\'')
                {
                    return true;
                }
            }

            return false;
        }

        public string Format(LocaleCode locale, string pattern, IReadOnlyDictionary<string, object?> args)
        {
            if (string.IsNullOrEmpty(pattern))
            {
                return string.Empty;
            }

            var safeArgs = args ?? TextArgs.Empty;
            if (safeArgs.Count == 0 && !NeedsFormatting(pattern))
            {
                return pattern;
            }

            try
            {
                var formatter = GetOrCreateFormatter(locale);
                return formatter.FormatMessage(pattern, safeArgs);
            }
            catch (Exception ex)
            {
                _onFormatError?.Invoke(pattern, ex);
                return pattern;
            }
        }

        private MessageFormatter GetOrCreateFormatter(LocaleCode locale)
        {
            return _formatters.GetOrAdd(locale, static code => new MessageFormatter(
                useCache: true,
                culture: code.ToCultureInfo()
            ));
        }
    }
}
