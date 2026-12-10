using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Localization.Tests.EditMode
{
    public sealed class LocalizationServiceTests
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
        public async Task LoadFormatAndSwitchLocale_UpdatesValuesAndNotifiesBindings()
        {
            var settings = CreateSettings("ja", "en");
            var source = CreateSource(
                "UiCommon",
                "ja",
                ("Confirm", "決定"),
                ("Items", "{count, plural, other {# 個}}")
            );
            var en = CreateTranslation(
                "UiCommon",
                "en",
                ("Confirm", "Confirm"),
                ("Items", "{count, plural, one {# item} other {# items}}")
            );
            var catalog = CreateCatalog(new[] { source }, new[] { en });

            using var service = LocalizationService.Create(settings).WithDirectCatalog(catalog).Build();
            using var scope = await service.LoadTableAsync("UiCommon");

            var confirmKey = new TextKey("UiCommon", "Confirm");
            var itemsKey = new TextKey("UiCommon", "Items");

            Assert.That(service.Get(confirmKey), Is.EqualTo("決定"));
            Assert.That(service.Format(itemsKey, ("count", 3)), Is.EqualTo("3 個"));

            var label = new Label();
            var notified = new List<LocaleCode>();
            service.LocaleChanged += code => notified.Add(code);

            using var binding = label.BindLocalizedText(service, confirmKey);
            Assert.That(label.text, Is.EqualTo("決定"));

            await service.SetLocaleAsync(LocaleCode.Parse("en"));

            Assert.That(service.CurrentLocale, Is.EqualTo(LocaleCode.Parse("en")));
            Assert.That(service.Get(confirmKey), Is.EqualTo("Confirm"));
            Assert.That(service.Format(itemsKey, ("count", 1)), Is.EqualTo("1 item"));
            Assert.That(label.text, Is.EqualTo("Confirm"));
            Assert.That(notified, Is.EqualTo(new[] { LocaleCode.Parse("en") }));
        }

        [Test]
        public async Task SetLocaleAsync_WhenLoaderFails_RollsBackToPreviousLocaleAndReleasesNewLoads()
        {
            var settings = CreateSettings("ja", "en");
            var sourceA = CreateSource("A", "ja", ("Title", "タイトルA"));
            var sourceB = CreateSource("B", "ja", ("Title", "タイトルB"));
            var frA = CreateTranslation("A", "fr", ("Title", "Titre A"));

            var loader = new FaultyLoader(
                new Dictionary<string, TextSourceTable> { ["A"] = sourceA, ["B"] = sourceB },
                new Dictionary<(string, LocaleCode), TextTranslationTable> { [("A", LocaleCode.Parse("fr"))] = frA },
                failOn: ("B", LocaleCode.Parse("fr"))
            );

            using var service = LocalizationService.Create(settings).WithLoader(loader).Build();
            using var scopeA = await service.LoadTableAsync("A");
            using var scopeB = await service.LoadTableAsync("B");

            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await service.SetLocaleAsync(LocaleCode.Parse("fr"))
            );

            Assert.That(service.CurrentLocale, Is.EqualTo(LocaleCode.Parse("ja")));
            Assert.That(service.Get(new TextKey("A", "Title")), Is.EqualTo("タイトルA"));
            Assert.That(loader.ReleasedCalls, Does.Contain(("A", (LocaleCode?)LocaleCode.Parse("fr"))));
        }

        [Test]
        public void LoadTableAsync_WhenTranslationFails_ReleasesAlreadyLoadedSourceAndTranslations()
        {
            var settings = CreateSettings("en-US", "en");
            var source = CreateSource("Shop", "ja", ("Buy", "購入"));
            var enUs = CreateTranslation("Shop", "en-US", ("Buy", "Buy"));

            var loader = new FaultyLoader(
                new Dictionary<string, TextSourceTable> { ["Shop"] = source },
                new Dictionary<(string, LocaleCode), TextTranslationTable>
                {
                    [("Shop", LocaleCode.Parse("en-US"))] = enUs,
                },
                failOn: ("Shop", LocaleCode.Parse("en"))
            );

            using var service = LocalizationService.Create(settings).WithLoader(loader).Build();

            Assert.ThrowsAsync<InvalidOperationException>(async () => await service.LoadTableAsync("Shop"));

            Assert.That(service.IsTableLoaded("Shop"), Is.False);
            Assert.That(loader.ReleasedCalls, Does.Contain(("Shop", (LocaleCode?)null)));
            Assert.That(loader.ReleasedCalls, Does.Contain(("Shop", (LocaleCode?)LocaleCode.Parse("en-US"))));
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

        private sealed class FaultyLoader : ITextTableLoader
        {
            private readonly Dictionary<string, TextSourceTable> _sources;
            private readonly Dictionary<(string, LocaleCode), TextTranslationTable> _translations;
            private readonly (string TableId, LocaleCode Locale) _failOn;

            public List<(string TableId, LocaleCode? Locale)> ReleasedCalls { get; } = new();

            public FaultyLoader(
                Dictionary<string, TextSourceTable> sources,
                Dictionary<(string, LocaleCode), TextTranslationTable> translations,
                (string TableId, LocaleCode Locale) failOn
            )
            {
                _sources = sources;
                _translations = translations;
                _failOn = failOn;
            }

            public ValueTask<TextSourceTable?> LoadSourceTableAsync(
                string tableId,
                CancellationToken cancellationToken = default
            )
            {
                _sources.TryGetValue(tableId, out var table);
                return new ValueTask<TextSourceTable?>(table);
            }

            public ValueTask<TextTranslationTable?> LoadTranslationTableAsync(
                string tableId,
                LocaleCode locale,
                CancellationToken cancellationToken = default
            )
            {
                if (tableId == _failOn.TableId && locale == _failOn.Locale)
                {
                    throw new InvalidOperationException("Simulated load failure.");
                }

                _translations.TryGetValue((tableId, locale), out var table);
                return new ValueTask<TextTranslationTable?>(table);
            }

            public void ReleaseTable(string tableId, LocaleCode? locale = null)
            {
                ReleasedCalls.Add((tableId, locale));
            }
        }
    }
}
