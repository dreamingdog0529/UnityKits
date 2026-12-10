using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Localization.VContainer;
using VContainer;

namespace UnityKits.Localization.Tests.EditMode.VContainer
{
    public sealed class LocalizationVContainerTests
    {
        private readonly List<UnityEngine.Object> _createdObjects = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _createdObjects.Count; i++)
            {
                if (_createdObjects[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                }
            }

            _createdObjects.Clear();
        }

        [Test]
        public void RegisterLocalization_ValidatesArguments()
        {
            var settings = CreateSettings("ja", "en");
            var builder = new ContainerBuilder();
            IContainerBuilder? nullBuilder = null;

            Assert.That(() => nullBuilder!.RegisterLocalization(settings), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => builder.RegisterLocalization(null!), Throws.TypeOf<ArgumentNullException>());

            var registration = builder.RegisterLocalization(settings);
            Assert.That(() => registration.WithDirectCatalog(null!), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => registration.WithLoader(null!), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => registration.WithFormatter(null!), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => registration.WithInitialLocale(LocaleCode.Empty), Throws.TypeOf<ArgumentException>());
            Assert.That(() => registration.Configure(null!), Throws.TypeOf<ArgumentNullException>());
        }

        [Test]
        public async Task RegisterLocalization_ResolvesSameInstanceAsServiceAndILocalizerWithOptions()
        {
            var settings = CreateSettings("ja", "en");
            var source = CreateSource("UiCommon", "ja", ("Confirm", "決定"));
            var en = CreateTranslation("UiCommon", "en", ("Confirm", "Confirm"));
            var catalog = CreateCatalog(new[] { source }, new[] { en });

            var builder = new ContainerBuilder();
            builder
                .RegisterLocalization(settings)
                .WithDirectCatalog(catalog)
                .WithInitialLocale(LocaleCode.Parse("en"))
                .WithPseudoLocalization(true);

            using var container = builder.Build();
            var service = container.Resolve<LocalizationService>();
            var localizer = container.Resolve<ILocalizer>();

            Assert.That(localizer, Is.SameAs(service));
            Assert.That(service.CurrentLocale, Is.EqualTo(LocaleCode.Parse("en")));
            Assert.That(service.IsPseudoLocalizationEnabled, Is.True);

            using var scope = await service.LoadTableAsync("UiCommon");
            Assert.That(localizer.Get(new TextKey("UiCommon", "Confirm")), Is.Not.EqualTo("Confirm"));

            service.IsPseudoLocalizationEnabled = false;
            Assert.That(localizer.Get(new TextKey("UiCommon", "Confirm")), Is.EqualTo("Confirm"));
        }

        [Test]
        public async Task RegisterLocalization_AppliesCustomLoaderFormatterAndConfigureViaResolver()
        {
            var settings = CreateSettings("ja", "en");
            settings.LogMissingKeyWarning = true;
            var source = CreateSource("UiCommon", "ja", ("Greeting", "Hello {name}"));
            var catalog = CreateCatalog(new[] { source }, Array.Empty<TextTranslationTable>());

            var warnings = new List<string>();
            var customLoader = new DirectTextTableLoader(catalog);
            var customFormatter = new PrefixFormatter("CUSTOM:");

            var builder = new ContainerBuilder();
            builder.RegisterInstance<ITextTableLoader>(customLoader);
            builder.RegisterInstance<IMessageFormatter>(customFormatter);
            builder.RegisterInstance<Action<string>>(msg => warnings.Add(msg));

            builder
                .RegisterLocalization(settings)
                .WithLoader(resolver => resolver.Resolve<ITextTableLoader>())
                .WithFormatter(resolver => resolver.Resolve<IMessageFormatter>())
                .Configure((locBuilder, resolver) => locBuilder.WithLogWarning(resolver.Resolve<Action<string>>()));

            using var container = builder.Build();
            var service = container.Resolve<LocalizationService>();

            using var scope = await service.LoadTableAsync("UiCommon");
            Assert.That(
                service.Format(new TextKey("UiCommon", "Greeting"), ("name", "World")),
                Is.EqualTo("CUSTOM:Hello {name}")
            );
            _ = service.Get(new TextKey("UiCommon", "MissingKey"));
            Assert.That(warnings.Count, Is.EqualTo(1));
        }

        private LocalizationSettings CreateSettings(string defaultLocale, string fallbackLocale)
        {
            var settings = ScriptableObject.CreateInstance<LocalizationSettings>();
            settings.DefaultLocale = defaultLocale;
            settings.FallbackLocale = fallbackLocale;
            settings.LogMissingKeyWarning = false;
            _createdObjects.Add(settings);
            return settings;
        }

        private TextSourceTable CreateSource(string tableId, string locale, params (string Key, string Text)[] entries)
        {
            var table = ScriptableObject.CreateInstance<TextSourceTable>();
            table.TableId = tableId;
            table.SourceLocale = locale;
            for (var i = 0; i < entries.Length; i++)
            {
                table.Entries.Add(new TextSourceEntry(entries[i].Key, entries[i].Text));
            }

            _createdObjects.Add(table);
            return table;
        }

        private TextTranslationTable CreateTranslation(
            string tableId,
            string locale,
            params (string Key, string Text)[] entries
        )
        {
            var table = ScriptableObject.CreateInstance<TextTranslationTable>();
            table.TableId = tableId;
            table.LocaleCode = locale;
            for (var i = 0; i < entries.Length; i++)
            {
                table.Entries.Add(new TextTranslationEntry(entries[i].Key, entries[i].Text));
            }

            _createdObjects.Add(table);
            return table;
        }

        private TextTableCatalog CreateCatalog(TextSourceTable[] sources, TextTranslationTable[] translations)
        {
            var catalog = ScriptableObject.CreateInstance<TextTableCatalog>();
            catalog.SourceTables.AddRange(sources);
            catalog.TranslationTables.AddRange(translations);
            _createdObjects.Add(catalog);
            return catalog;
        }

        private sealed class PrefixFormatter : IMessageFormatter
        {
            private readonly string _prefix;

            public PrefixFormatter(string prefix)
            {
                _prefix = prefix;
            }

            public string Format(LocaleCode locale, string pattern, IReadOnlyDictionary<string, object?> args)
            {
                return _prefix + pattern;
            }
        }
    }
}
