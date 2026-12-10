using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityKits.Localization.R3;

namespace UnityKits.Localization.Tests.EditMode.R3
{
    public sealed class LocalizationR3Tests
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
        public void Extensions_ValidateNullArguments()
        {
            var settings = CreateSettings("ja", "en");
            using var service = LocalizationService.Create(settings).Build();
            ILocalizer? nullLocalizer = null;
            var key = new TextKey("Ui", "Confirm");

            Assert.That(() => nullLocalizer!.ObserveLocale(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullLocalizer!.ObserveText(key), Throws.TypeOf<ArgumentNullException>());
            Assert.That(
                () => nullLocalizer!.ObserveText(key, () => TextArgs.Empty),
                Throws.TypeOf<ArgumentNullException>()
            );
            Assert.That(() => service.ObserveText(key, null!), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullLocalizer!.ObserveFont(), Throws.TypeOf<ArgumentNullException>());
        }

        [Test]
        public async Task ObserveLocale_EmitsCurrentTracksChangesAndStopsOnDispose()
        {
            var settings = CreateSettings("ja", "en");
            using var service = LocalizationService.Create(settings).Build();

            var observed = new List<LocaleCode>();
            var subscription = service.ObserveLocale().Subscribe(locale => observed.Add(locale));

            Assert.That(observed, Is.EqualTo(new[] { LocaleCode.Parse("ja") }));

            await service.SetLocaleAsync(LocaleCode.Parse("en"));
            Assert.That(observed, Is.EqualTo(new[] { LocaleCode.Parse("ja"), LocaleCode.Parse("en") }));

            subscription.Dispose();

            await service.SetLocaleAsync(LocaleCode.Parse("fr"));
            Assert.That(observed.Count, Is.EqualTo(2));
        }

        [Test]
        public async Task ObserveText_EmitsInitialTracksLocaleSwitchAndStopsOnDispose()
        {
            var settings = CreateSettings("ja", "en");
            var source = CreateSource("UiCommon", "ja", ("Confirm", "決定"), ("Greeting", "こんにちは、{name}さん"));
            var en = CreateTranslation("UiCommon", "en", ("Confirm", "Confirm"), ("Greeting", "Hello, {name}"));
            var catalog = CreateCatalog(new[] { source }, new[] { en });

            using var service = LocalizationService.Create(settings).WithDirectCatalog(catalog).Build();
            using var scope = await service.LoadTableAsync("UiCommon");

            var confirmKey = new TextKey("UiCommon", "Confirm");
            var greetingKey = new TextKey("UiCommon", "Greeting");
            var playerName = "Alice";

            var confirmValues = new List<string>();
            var greetingValues = new List<string>();

            var confirmSub = service.ObserveText(confirmKey).Subscribe(text => confirmValues.Add(text));
            var greetingSub = service
                .ObserveText(greetingKey, () => new Dictionary<string, object?> { ["name"] = playerName })
                .Subscribe(text => greetingValues.Add(text));

            Assert.That(confirmValues, Is.EqualTo(new[] { "決定" }));
            Assert.That(greetingValues, Is.EqualTo(new[] { "こんにちは、Aliceさん" }));

            playerName = "Bob";
            await service.SetLocaleAsync(LocaleCode.Parse("en"));

            Assert.That(confirmValues, Is.EqualTo(new[] { "決定", "Confirm" }));
            Assert.That(greetingValues, Is.EqualTo(new[] { "こんにちは、Aliceさん", "Hello, Bob" }));

            confirmSub.Dispose();
            greetingSub.Dispose();

            await service.SetLocaleAsync(LocaleCode.Parse("ja"));
            Assert.That(confirmValues.Count, Is.EqualTo(2));
            Assert.That(greetingValues.Count, Is.EqualTo(2));
        }

        [Test]
        public async Task ObserveFont_EmitsInitialTracksLocaleSwitchAndStopsOnDispose()
        {
            var jaFont = CreateFontAsset("JaFont");
            var enFont = CreateFontAsset("EnFont");

            var settings = CreateSettings("ja", "en");
            settings.LocaleFonts.Add(new LocaleFontEntry("ja", jaFont));
            settings.LocaleFonts.Add(new LocaleFontEntry("en", enFont));

            using var service = LocalizationService.Create(settings).Build();
            var observedFonts = new List<ResolvedFont>();

            var subscription = service.ObserveFont().Subscribe(font => observedFonts.Add(font));

            Assert.That(observedFonts.Count, Is.EqualTo(1));
            Assert.That(observedFonts[0].FontAsset, Is.SameAs(jaFont));
            Assert.That(observedFonts[0].MatchedLocale, Is.EqualTo(LocaleCode.Parse("ja")));

            await service.SetLocaleAsync(LocaleCode.Parse("en"));

            Assert.That(observedFonts.Count, Is.EqualTo(2));
            Assert.That(observedFonts[1].FontAsset, Is.SameAs(enFont));
            Assert.That(observedFonts[1].MatchedLocale, Is.EqualTo(LocaleCode.Parse("en")));

            subscription.Dispose();

            await service.SetLocaleAsync(LocaleCode.Parse("ja"));
            Assert.That(observedFonts.Count, Is.EqualTo(2));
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

        private FontAsset CreateFontAsset(string assetName)
        {
            var fontAsset = ScriptableObject.CreateInstance<FontAsset>();
            fontAsset.name = assetName;
            _createdObjects.Add(fontAsset);
            return fontAsset;
        }
    }
}
