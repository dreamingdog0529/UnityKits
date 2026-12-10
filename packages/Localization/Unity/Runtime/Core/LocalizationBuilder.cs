using System;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace UnityKits.Localization
{
    public sealed partial class LocalizationBuilder
    {
        private readonly LocalizationOptions _options;
        private ITextTableDataLoader? _loader;
        private bool _ownsLoader;
        private IMessageFormatter? _formatter;
        private bool _pseudoLocalizationEnabled;
        private LocaleCode _initialLocale;
        private ILogger<LocalizationService>? _logger;
        private Action<string>? _logWarning;
        private Action<string, Exception?>? _logError;

        internal LocalizationBuilder(LocalizationOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public LocalizationBuilder WithLoader(ITextTableDataLoader loader)
        {
            return WithLoader(loader, ownsLoader: false);
        }

        internal LocalizationBuilder WithLoader(ITextTableDataLoader loader, bool ownsLoader)
        {
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _ownsLoader = ownsLoader;
            return this;
        }

        public LocalizationBuilder WithFormatter(IMessageFormatter formatter)
        {
            _formatter = formatter ?? throw new ArgumentNullException(nameof(formatter));
            return this;
        }

        public LocalizationBuilder WithPseudoLocalization(bool enabled = true)
        {
            _pseudoLocalizationEnabled = enabled;
            return this;
        }

        public LocalizationBuilder WithInitialLocale(LocaleCode locale)
        {
            if (locale.IsEmpty)
            {
                throw new ArgumentException("Initial locale must not be empty.", nameof(locale));
            }

            _initialLocale = locale;
            return this;
        }

        public LocalizationBuilder WithLogger(ILogger<LocalizationService>? logger)
        {
            _logger = logger;
            return this;
        }

        public LocalizationBuilder WithLogWarning(Action<string> logWarning)
        {
            _logWarning = logWarning ?? throw new ArgumentNullException(nameof(logWarning));
            return this;
        }

        public LocalizationBuilder WithLogError(Action<string, Exception?> logError)
        {
            _logError = logError ?? throw new ArgumentNullException(nameof(logError));
            return this;
        }

        public LocalizationService Build()
        {
            var loader = _loader;
            var ownsLoader = _ownsLoader;
            if (loader is null)
            {
                ResolveDefaultLoader(ref loader);
                loader ??= new InMemoryTextTableDataLoader();
                ownsLoader = false;
            }

            var logWarning = _logWarning;
            var logError = _logError;
            if (_logger is null && (logWarning is null || logError is null))
            {
                ResolveDefaultLogHandlers(ref logWarning, ref logError);
            }

            var logger = _logger ?? NullLogger<LocalizationService>.Instance;
            logWarning ??= message => LocalizationLog.LogWarning(logger, message);
            logError ??= (message, exception) => LocalizationLog.LogError(logger, message, exception);
            var formatter = _formatter
                ?? new IcuMessageFormatter(
                    (pattern, ex) =>
                        logError($"[UnityKits.Localization] Failed to format ICU pattern '{pattern}': {ex.Message}", ex)
                );

            var service = new LocalizationService(
                _options,
                loader,
                ownsLoader,
                formatter,
                _pseudoLocalizationEnabled,
                _initialLocale,
                logWarning,
                logError
            );
            OnBuilt(service);
            return service;
        }

        partial void ResolveDefaultLoader(ref ITextTableDataLoader? loader);

        partial void ResolveDefaultLogHandlers(
            ref Action<string>? logWarning,
            ref Action<string, Exception?>? logError
        );

        partial void OnBuilt(LocalizationService service);
    }

    internal static class LocalizationLog
    {
        private static readonly Action<ILogger, string, Exception?> _logWarningMessage = LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(1, "LocalizationWarning"),
            "{Message}"
        );

        private static readonly Action<ILogger, string, Exception?> _logErrorMessage = LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(2, "LocalizationError"),
            "{Message}"
        );

        public static void LogWarning(ILogger logger, string message)
        {
            _logWarningMessage(logger, message, null);
        }

        public static void LogError(ILogger logger, string message, Exception? exception)
        {
            _logErrorMessage(logger, message, exception);
        }
    }
}
