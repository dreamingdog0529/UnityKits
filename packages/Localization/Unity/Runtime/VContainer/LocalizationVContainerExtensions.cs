using System;
using System.Collections.Generic;
using VContainer;

namespace UnityKits.Localization.VContainer
{
    public static class LocalizationVContainerExtensions
    {
        public static LocalizationRegistrationBuilder RegisterLocalization(
            this IContainerBuilder builder,
            LocalizationSettings settings,
            Lifetime lifetime = Lifetime.Singleton
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            var configurers = new List<Action<LocalizationBuilder, IObjectResolver>>();
            builder
                .Register(
                    resolver =>
                    {
                        var localizationBuilder = LocalizationService.Create(settings);
                        for (var i = 0; i < configurers.Count; i++)
                        {
                            configurers[i](localizationBuilder, resolver);
                        }

                        return localizationBuilder.Build();
                    },
                    lifetime
                )
                .AsSelf()
                .As<ILocalizer>();

            return new LocalizationRegistrationBuilder(configurers);
        }
    }

    public sealed class LocalizationRegistrationBuilder
    {
        private readonly List<Action<LocalizationBuilder, IObjectResolver>> _configurers;

        internal LocalizationRegistrationBuilder(List<Action<LocalizationBuilder, IObjectResolver>> configurers)
        {
            _configurers = configurers;
        }

        public LocalizationRegistrationBuilder WithDirectCatalog(TextTableCatalog catalog)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException(nameof(catalog));
            }

            return Configure((builder, _) => builder.WithDirectCatalog(catalog));
        }

        public LocalizationRegistrationBuilder WithResources(string basePath = "Localization")
        {
            return Configure((builder, _) => builder.WithResources(basePath));
        }

        public LocalizationRegistrationBuilder WithLoader(Func<IObjectResolver, ITextTableLoader> loaderFactory)
        {
            if (loaderFactory is null)
            {
                throw new ArgumentNullException(nameof(loaderFactory));
            }

            return Configure((builder, resolver) => builder.WithLoader(loaderFactory(resolver)));
        }

        public LocalizationRegistrationBuilder WithFormatter(Func<IObjectResolver, IMessageFormatter> formatterFactory)
        {
            if (formatterFactory is null)
            {
                throw new ArgumentNullException(nameof(formatterFactory));
            }

            return Configure((builder, resolver) => builder.WithFormatter(formatterFactory(resolver)));
        }

        public LocalizationRegistrationBuilder WithPseudoLocalization(bool enabled = true)
        {
            return Configure((builder, _) => builder.WithPseudoLocalization(enabled));
        }

        public LocalizationRegistrationBuilder WithInitialLocale(LocaleCode locale)
        {
            if (locale.IsEmpty)
            {
                throw new ArgumentException("Initial locale must not be empty.", nameof(locale));
            }

            return Configure((builder, _) => builder.WithInitialLocale(locale));
        }

        public LocalizationRegistrationBuilder Configure(Action<LocalizationBuilder, IObjectResolver> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _configurers.Add(configure);
            return this;
        }
    }
}
