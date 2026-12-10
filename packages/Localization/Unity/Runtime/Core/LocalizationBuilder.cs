using System;

namespace UnityKits.Localization
{
    public sealed class LocalizationBuilder
    {
        private readonly LocalizationSettings _settings;
        private ITextTableLoader? _loader;
        private bool _ownsLoader;
        private IMessageFormatter? _formatter;
        private bool _pseudoLocalizationEnabled;
        private LocaleCode _initialLocale;
        private Action<string>? _logWarning;
        private Action<string, Exception?>? _logError;

        internal LocalizationBuilder(LocalizationSettings settings)
        {
            _settings = settings != null ? settings : throw new ArgumentNullException(nameof(settings));
        }

        public LocalizationBuilder WithLoader(ITextTableLoader loader)
        {
            return WithLoader(loader, ownsLoader: false);
        }

        internal LocalizationBuilder WithLoader(ITextTableLoader loader, bool ownsLoader)
        {
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _ownsLoader = ownsLoader;
            return this;
        }

        public LocalizationBuilder WithDirectCatalog(TextTableCatalog catalog)
        {
            return WithLoader(new DirectTextTableLoader(catalog), ownsLoader: false);
        }

        public LocalizationBuilder WithResources(string basePath = "Localization")
        {
            return WithLoader(new ResourcesTextTableLoader(basePath), ownsLoader: false);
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
            var loader = _loader ?? new ResourcesTextTableLoader();
            var logError = _logError ?? DefaultLogError;
            var logWarning = _logWarning ?? DefaultLogWarning;
            var formatter = _formatter
                ?? new IcuMessageFormatter(
                    (pattern, ex) =>
                        logError($"[UnityKits.Localization] Failed to format ICU pattern '{pattern}': {ex.Message}", ex)
                );

            return new LocalizationService(
                _settings,
                loader,
                _ownsLoader,
                formatter,
                _pseudoLocalizationEnabled,
                _initialLocale,
                logWarning,
                logError
            );
        }

        private static void DefaultLogWarning(string message)
        {
            UnityEngine.Debug.LogWarning(message);
        }

        private static void DefaultLogError(string message, Exception? exception)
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
    }
}
