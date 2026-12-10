using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityKits.AssetLoading;
using UnityKits.Localization.AssetLoading;

namespace UnityKits.Localization.Tests.EditMode.AssetLoading
{
    public sealed class AssetLoadingTextTableLoaderTests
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
        public void Constructor_AndExtension_ValidateArguments()
        {
            using var assetLoader = new AssetLoader(new MockAssetBackend());
            var settings = CreateSettings("ja", "en");

            Assert.That(() => new AssetLoadingTextTableLoader(null!), Throws.TypeOf<ArgumentNullException>());
            Assert.That(
                () => new AssetLoadingTextTableLoader(assetLoader, sourceAddressTemplate: ""),
                Throws.TypeOf<ArgumentException>()
            );
            Assert.That(
                () => new AssetLoadingTextTableLoader(assetLoader, translationAddressTemplate: "   "),
                Throws.TypeOf<ArgumentException>()
            );

            LocalizationBuilder? nullBuilder = null;
            Assert.That(() => nullBuilder!.WithAssetLoading(assetLoader), Throws.TypeOf<ArgumentNullException>());
            Assert.That(
                () => LocalizationService.Create(settings).WithAssetLoading(null!),
                Throws.TypeOf<ArgumentNullException>()
            );
        }

        [Test]
        public async Task WithAssetLoading_LoadsSwitchesLocaleAndReleasesLeases()
        {
            var settings = CreateSettings("ja", "en");
            var source = CreateSource("UiCommon", "ja", ("Confirm", "決定"));
            var ja = CreateTranslation("UiCommon", "ja", ("Confirm", "決定"));
            var en = CreateTranslation("UiCommon", "en", ("Confirm", "Confirm"));
            var fr = CreateTranslation("UiCommon", "fr", ("Confirm", "Confirmer"));

            var backend = new MockAssetBackend();
            backend.Register("Localization/UiCommon", source);
            backend.Register("Localization/UiCommon/ja", ja);
            backend.Register("Localization/UiCommon/en", en);
            backend.Register("Localization/UiCommon/fr", fr);

            using var assetLoader = new AssetLoader(backend);
            using var service = LocalizationService.Create(settings).WithAssetLoading(assetLoader).Build();
            var confirmKey = new TextKey("UiCommon", "Confirm");

            using (await service.LoadTableAsync("UiCommon"))
            {
                Assert.That(service.Get(confirmKey), Is.EqualTo("決定"));
                Assert.That(assetLoader.IsLoaded<TextSourceTable>("Localization/UiCommon"), Is.True);
                Assert.That(assetLoader.IsLoaded<TextTranslationTable>("Localization/UiCommon/ja"), Is.True);
                Assert.That(assetLoader.IsLoaded<TextTranslationTable>("Localization/UiCommon/en"), Is.True);

                await service.SetLocaleAsync(LocaleCode.Parse("fr"));

                Assert.That(service.Get(confirmKey), Is.EqualTo("Confirmer"));
                Assert.That(assetLoader.IsLoaded<TextTranslationTable>("Localization/UiCommon/fr"), Is.True);
                Assert.That(assetLoader.IsLoaded<TextTranslationTable>("Localization/UiCommon/en"), Is.True);
                Assert.That(assetLoader.IsLoaded<TextTranslationTable>("Localization/UiCommon/ja"), Is.False);
                Assert.That(backend.ReleasedAddresses, Does.Contain("Localization/UiCommon/ja"));
            }

            Assert.That(assetLoader.LoadedCount, Is.EqualTo(0));
            Assert.That(backend.ReleasedAddresses, Does.Contain("Localization/UiCommon"));
            Assert.That(backend.ReleasedAddresses, Does.Contain("Localization/UiCommon/en"));
            Assert.That(backend.ReleasedAddresses, Does.Contain("Localization/UiCommon/fr"));
        }

        [Test]
        public async Task CustomAddressTemplates_AndDispose_ReleaseAllHeldLeases()
        {
            var source = CreateSource("Menu", "ja", ("Start", "開始"));
            var en = CreateTranslation("Menu", "en", ("Start", "Start"));

            var backend = new MockAssetBackend();
            backend.Register("Tables/Menu/Source", source);
            backend.Register("Tables/Menu/Lang_en", en);

            using var assetLoader = new AssetLoader(backend);
            var loader = new AssetLoadingTextTableLoader(
                assetLoader,
                sourceAddressTemplate: "Tables/{TableId}/Source",
                translationAddressTemplate: "Tables/{TableId}/Lang_{Locale}"
            );

            var loadedSource = await loader.LoadSourceTableAsync("Menu");
            var loadedEn = await loader.LoadTranslationTableAsync("Menu", LocaleCode.Parse("en"));

            Assert.That(loadedSource, Is.SameAs(source));
            Assert.That(loadedEn, Is.SameAs(en));
            Assert.That(assetLoader.LoadedCount, Is.EqualTo(2));

            loader.Dispose();

            Assert.That(assetLoader.LoadedCount, Is.EqualTo(0));
            Assert.That(backend.ReleasedAddresses, Does.Contain("Tables/Menu/Source"));
            Assert.That(backend.ReleasedAddresses, Does.Contain("Tables/Menu/Lang_en"));
            Assert.ThrowsAsync<ObjectDisposedException>(async () => await loader.LoadSourceTableAsync("Menu"));
            Assert.ThrowsAsync<ObjectDisposedException>(async () =>
                await loader.LoadTranslationTableAsync("Menu", LocaleCode.Parse("en"))
            );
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

        [Test]
        public async Task LoadTableAsync_WhenSourceLocaleHasNoTranslationAsset_FallsBackToSourceWithoutError()
        {
            var settings = CreateSettings("ja", "en");
            var source = CreateSource("Story", "ja", ("Intro", "物語の始まり"));
            var en = CreateTranslation("Story", "en", ("Intro", "The Beginning"));

            var backend = new MockAssetBackend();
            backend.Register("Localization/Story", source);
            backend.Register("Localization/Story/en", en);

            using var assetLoader = new AssetLoader(backend);
            using var service = LocalizationService.Create(settings).WithAssetLoading(assetLoader).Build();
            using var scope = await service.LoadTableAsync("Story");

            Assert.That(service.Get(new TextKey("Story", "Intro")), Is.EqualTo("物語の始まり"));

            await service.SetLocaleAsync(LocaleCode.Parse("en-US"));
            Assert.That(service.Get(new TextKey("Story", "Intro")), Is.EqualTo("The Beginning"));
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

        private sealed class MockAssetBackend : IAssetBackend
        {
            private readonly Dictionary<string, object> _assets = new(StringComparer.Ordinal);

            public List<string> ReleasedAddresses { get; } = new();

            public void Register(string address, object asset)
            {
                _assets[address] = asset;
            }

            public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
                where T : class
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_assets.TryGetValue(address, out var raw) && raw is T typed)
                {
                    return new ValueTask<LoadedAsset<T>>(
                        new LoadedAsset<T>(typed, () => ReleasedAddresses.Add(address))
                    );
                }

                throw new KeyNotFoundException($"Asset not found at address '{address}'.");
            }
        }
    }
}
