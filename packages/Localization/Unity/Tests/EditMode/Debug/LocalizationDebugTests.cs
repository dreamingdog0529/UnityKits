using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityKits.Debug.Signals;
using UnityKits.Localization.Debug;

namespace UnityKits.Localization.Tests.EditMode.Debug
{
    public sealed class LocalizationDebugTests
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
        public void BindDebug_ValidatesArguments()
        {
            var settings = CreateSettings("ja", "en");
            using var service = LocalizationService.Create(settings).Build();
            using var host = SignalHost.Create().Build();
            LocalizationService? nullService = null;

            Assert.That(() => nullService!.BindDebug(host), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => service.BindDebug(null!), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => service.BindDebug(host, sectionName: ""), Throws.TypeOf<ArgumentException>());
            Assert.That(() => service.BindDebug(host, sectionName: "   "), Throws.TypeOf<ArgumentException>());
            Assert.That(() => service.BindDebug(host, controlPrefix: ""), Throws.TypeOf<ArgumentException>());
            Assert.That(() => service.BindDebug(host, controlPrefix: "   "), Throws.TypeOf<ArgumentException>());
        }

        [Test]
        public async Task BindDebug_CapturesSnapshotControlsServiceAndUnregistersOnDispose()
        {
            var jaFont = CreateFontAsset("JaFont");
            var jaFallback = CreateFontAsset("EmojiFallback");
            var enFont = CreateFontAsset("EnFont");

            var settings = CreateSettings("ja", "en");
            settings.SupportedLocales.Add(new LocaleDefinition("ja", "Japanese"));
            settings.SupportedLocales.Add(new LocaleDefinition("en", "English"));
            settings.LocaleFonts.Add(new LocaleFontEntry("ja", jaFont, fallbackFontAssets: new[] { jaFallback }));
            settings.LocaleFonts.Add(new LocaleFontEntry("en", enFont));

            var source = CreateSource("UiCommon", "ja", ("Confirm", "決定"));
            var en = CreateTranslation("UiCommon", "en", ("Confirm", "Confirm"));
            var catalog = CreateCatalog(new[] { source }, new[] { en });

            using var service = LocalizationService.Create(settings).WithDirectCatalog(catalog).Build();
            using var scope = await service.LoadTableAsync("UiCommon");

            _ = service.Get(new TextKey("UiCommon", "MissingKey"));

            using var host = SignalHost.Create().Build();
            using (service.BindDebug(host))
            {
                var snapshot = host.CaptureSnapshot();
                Assert.That(snapshot.Sections.Count, Is.EqualTo(1));
                Assert.That(snapshot.Sections[0].Name, Is.EqualTo("localization"));
                Assert.That(snapshot.Sections[0].Data.HasValue, Is.True);

                var data = snapshot.Sections[0].Data!.Value;
                Assert.That(data.GetProperty("currentLocale").GetString(), Is.EqualTo("ja"));
                Assert.That(ReadStringArray(data.GetProperty("supportedLocales")), Is.EqualTo(new[] { "ja", "en" }));
                Assert.That(data.GetProperty("pseudoLocalization").GetBoolean(), Is.False);
                Assert.That(ReadStringArray(data.GetProperty("loadedTables")), Is.EqualTo(new[] { "UiCommon" }));
                Assert.That(
                    ReadStringArray(data.GetProperty("missingKeys")),
                    Is.EqualTo(new[] { "UiCommon.MissingKey" })
                );

                var fontDto = data.GetProperty("resolvedFont");
                Assert.That(fontDto.GetProperty("matchedLocale").GetString(), Is.EqualTo("ja"));
                Assert.That(fontDto.GetProperty("fontAssetName").GetString(), Is.EqualTo("JaFont"));
                Assert.That(fontDto.GetProperty("fontName").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(fontDto.GetProperty("fallbackCount").GetInt32(), Is.EqualTo(1));

                Assert.That((await host.SetValueAsync("localization.pseudoLocalization", true)).IsSuccess, Is.True);
                Assert.That(service.IsPseudoLocalizationEnabled, Is.True);

                Assert.That((await host.SetValueAsync("localization.locale", "en")).IsSuccess, Is.True);
                Assert.That(service.CurrentLocale, Is.EqualTo(LocaleCode.Parse("en")));

                Assert.That((await host.InvokeAsync("localization.clearMissingKeys")).IsSuccess, Is.True);
                Assert.That(service.RecordedMissingKeys, Is.Empty);

                var updated = host.CaptureSnapshot().Sections[0].Data!.Value;
                Assert.That(updated.GetProperty("currentLocale").GetString(), Is.EqualTo("en"));
                Assert.That(updated.GetProperty("pseudoLocalization").GetBoolean(), Is.True);
                Assert.That(updated.GetProperty("missingKeys").GetArrayLength(), Is.EqualTo(0));
                Assert.That(
                    updated.GetProperty("resolvedFont").GetProperty("matchedLocale").GetString(),
                    Is.EqualTo("en")
                );
                Assert.That(
                    updated.GetProperty("resolvedFont").GetProperty("fontAssetName").GetString(),
                    Is.EqualTo("EnFont")
                );
                Assert.That(updated.GetProperty("resolvedFont").GetProperty("fallbackCount").GetInt32(), Is.EqualTo(0));
            }

            Assert.That(host.CaptureSnapshot().Sections, Is.Empty);
            Assert.That(host.CaptureSnapshot().Nodes, Is.Empty);
        }

        [Test]
        public async Task BindDebug_LocaleSelectPreventsReentryWhileAsyncSwitchIsInFlight()
        {
            var settings = CreateSettings("ja", "en");
            settings.SupportedLocales.Add(new LocaleDefinition("ja", "Japanese"));
            settings.SupportedLocales.Add(new LocaleDefinition("en", "English"));
            settings.SupportedLocales.Add(new LocaleDefinition("fr", "French"));

            var gate = new TaskCompletionSource<TextTranslationTable?>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var loader = new DeferredTranslationLoader(gate);

            using var service = LocalizationService.Create(settings).WithLoader(loader).Build();
            using var scope = await service.LoadTableAsync("UiCommon");
            using var host = SignalHost.Create().Build();

            using (service.BindDebug(host))
            {
                var firstResult = await host.SetValueAsync("localization.locale", "fr");
                Assert.That(firstResult.IsSuccess, Is.True);

                var secondResult = await host.SetValueAsync("localization.locale", "en");
                Assert.That(secondResult.IsSuccess, Is.False);
                Assert.That(loader.FrLoadCount, Is.EqualTo(1));

                gate.SetResult(null);
                for (
                    var i = 0;
                    i < 50
                        && (
                            service.CurrentLocale != LocaleCode.Parse("fr")
                            || !(host.TryGetNode("localization.locale", out var localeNode) && localeNode!.IsEnabled)
                        );
                    i++
                )
                {
                    await Task.Delay(5);
                }

                Assert.That(service.CurrentLocale, Is.EqualTo(LocaleCode.Parse("fr")));

                var afterCompleteResult = await host.SetValueAsync("localization.locale", "en");
                Assert.That(afterCompleteResult.IsSuccess, Is.True);
                Assert.That(service.CurrentLocale, Is.EqualTo(LocaleCode.Parse("en")));
            }
        }

        private static string[] ReadStringArray(JsonElement element)
        {
            var result = new string[element.GetArrayLength()];
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = element[i].GetString() ?? string.Empty;
            }

            return result;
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

        private sealed class DeferredTranslationLoader : ITextTableLoader
        {
            private readonly TaskCompletionSource<TextTranslationTable?> _frGate;

            public DeferredTranslationLoader(TaskCompletionSource<TextTranslationTable?> frGate)
            {
                _frGate = frGate;
            }

            public int FrLoadCount { get; private set; }

            public ValueTask<TextSourceTable?> LoadSourceTableAsync(
                string tableId,
                CancellationToken cancellationToken = default
            )
            {
                return new ValueTask<TextSourceTable?>((TextSourceTable?)null);
            }

            public ValueTask<TextTranslationTable?> LoadTranslationTableAsync(
                string tableId,
                LocaleCode locale,
                CancellationToken cancellationToken = default
            )
            {
                if (locale == LocaleCode.Parse("fr"))
                {
                    FrLoadCount++;
                    return new ValueTask<TextTranslationTable?>(_frGate.Task);
                }

                return new ValueTask<TextTranslationTable?>((TextTranslationTable?)null);
            }

            public void ReleaseTable(string tableId, LocaleCode? locale = null) { }
        }
    }
}
