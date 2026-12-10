using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Localization.Tests
{
    [TestFixture]
    public sealed class FallbackAndScopeTests
    {
        private static readonly string[] _expectedBattleTableIds = { "Battle" };

        [Test]
        public async Task FallbackChain_ResolvesExactThenParentThenExplicitThenDefaultFallbackThenSource()
        {
            var options = new LocalizationOptions
            {
                DefaultLocale = "zh-Hant-HK",
                FallbackLocale = "en",
                MissingKeyBehavior = MissingKeyBehavior.FallbackToSource,
                LogMissingKeyWarning = false,
            };
            options.SupportedLocales.Add(new LocaleOption("zh-Hant-HK", "Hong Kong"));
            options.SupportedLocales.Add(new LocaleOption("zh-Hant", "Traditional", "zh-Hans"));
            options.SupportedLocales.Add(new LocaleOption("zh-Hans", "Simplified"));

            var loader = new InMemoryTextTableDataLoader()
                .AddSource(
                    "Menu",
                    LocaleCode.Parse("ja"),
                    new Dictionary<string, string>
                    {
                        ["Exact"] = "原文1",
                        ["Parent"] = "原文2",
                        ["Explicit"] = "原文3",
                        ["DefaultFallback"] = "原文4",
                        ["SourceOnly"] = "原文5",
                    }
                )
                .AddTranslation(
                    "Menu",
                    LocaleCode.Parse("zh-Hant-HK"),
                    new Dictionary<string, string> { ["Exact"] = "香港" }
                )
                .AddTranslation(
                    "Menu",
                    LocaleCode.Parse("zh-Hant"),
                    new Dictionary<string, string> { ["Exact"] = "繁體", ["Parent"] = "親ロケール" }
                )
                .AddTranslation(
                    "Menu",
                    LocaleCode.Parse("zh-Hans"),
                    new Dictionary<string, string> { ["Explicit"] = "明示フォールバック" }
                )
                .AddTranslation(
                    "Menu",
                    LocaleCode.Parse("en"),
                    new Dictionary<string, string> { ["DefaultFallback"] = "Default Fallback" }
                );

            using var service = LocalizationService.Create(options).WithLoader(loader).Build();
            using var scope = await service.LoadTableAsync("Menu");

            var chain = service.BuildFallbackChain(LocaleCode.Parse("zh-Hant-HK"));
            Assert.That(
                chain,
                Is.EqualTo(
                    new[]
                    {
                        LocaleCode.Parse("zh-Hant-HK"),
                        LocaleCode.Parse("zh-Hant"),
                        LocaleCode.Parse("zh-Hans"),
                        LocaleCode.Parse("zh"),
                        LocaleCode.Parse("en"),
                    }
                )
            );

            Assert.That(service.Get(new TextKey("Menu", "Exact")), Is.EqualTo("香港"));
            Assert.That(service.Get(new TextKey("Menu", "Parent")), Is.EqualTo("親ロケール"));
            Assert.That(service.Get(new TextKey("Menu", "Explicit")), Is.EqualTo("明示フォールバック"));
            Assert.That(service.Get(new TextKey("Menu", "DefaultFallback")), Is.EqualTo("Default Fallback"));
            Assert.That(service.Get(new TextKey("Menu", "SourceOnly")), Is.EqualTo("原文5"));
            Assert.That(service.Get(new TextKey("Menu", "Unknown")), Is.EqualTo("[Menu.Unknown]"));
            Assert.That(service.RecordedMissingKeys, Does.Contain(new TextKey("Menu", "Unknown")));
        }

        [Test]
        public async Task ExplicitFallbackCycle_TerminatesWithoutDuplicatesAndSkipsWhitespaceTranslations()
        {
            var options = new LocalizationOptions
            {
                DefaultLocale = "zh-Hant-HK",
                FallbackLocale = "en",
                MissingKeyBehavior = MissingKeyBehavior.ReturnKey,
                LogMissingKeyWarning = false,
            };
            options.SupportedLocales.Add(new LocaleOption("zh-Hant-HK", "HK", "zh-Hant"));
            options.SupportedLocales.Add(new LocaleOption("zh-Hant", "TW", "zh-Hant-HK"));

            var loader = new InMemoryTextTableDataLoader()
                .AddSource(
                    "Ui",
                    LocaleCode.Parse("ja"),
                    new Dictionary<string, string> { ["WhitespaceTest"] = "原文", ["SourceOnly"] = "原文のみ" }
                )
                .AddTranslation(
                    "Ui",
                    LocaleCode.Parse("zh-Hant-HK"),
                    new Dictionary<string, string> { ["WhitespaceTest"] = "   \t " }
                )
                .AddTranslation(
                    "Ui",
                    LocaleCode.Parse("zh-Hant"),
                    new Dictionary<string, string> { ["WhitespaceTest"] = "繁體" }
                );

            using var service = LocalizationService.Create(options).WithLoader(loader).Build();
            using var scope = await service.LoadTableAsync("Ui");

            var chain = service.BuildFallbackChain(LocaleCode.Parse("zh-Hant-HK"));
            Assert.That(
                chain,
                Is.EqualTo(
                    new[]
                    {
                        LocaleCode.Parse("zh-Hant-HK"),
                        LocaleCode.Parse("zh-Hant"),
                        LocaleCode.Parse("zh"),
                        LocaleCode.Parse("en"),
                    }
                )
            );
            Assert.That(service.Get(new TextKey("Ui", "WhitespaceTest")), Is.EqualTo("繁體"));
            Assert.That(service.Get(new TextKey("Ui", "SourceOnly")), Is.EqualTo("SourceOnly"));
            Assert.That(service.RecordedMissingKeys, Does.Contain(new TextKey("Ui", "SourceOnly")));
        }

        [Test]
        public async Task MissingKeyBehaviors_ReturnBracketedKeyAndTryGetAndClearRecordedMissingKeys()
        {
            var options = new LocalizationOptions
            {
                DefaultLocale = "fr",
                FallbackLocale = "en",
                MissingKeyBehavior = MissingKeyBehavior.ReturnBracketedKey,
                LogMissingKeyWarning = false,
            };
            var loader = new InMemoryTextTableDataLoader().AddSource(
                "Ui",
                LocaleCode.Parse("ja"),
                new Dictionary<string, string> { ["SourceOnly"] = "原文" }
            );

            using var service = LocalizationService.Create(options).WithLoader(loader).Build();
            using var scope = await service.LoadTableAsync("Ui");

            Assert.That(service.Get(new TextKey("Ui", "SourceOnly")), Is.EqualTo("[Ui.SourceOnly]"));
            Assert.That(service.Get(new TextKey("Unloaded", "Any")), Is.EqualTo("[Unloaded.Any]"));
            Assert.That(service.Get(TextKey.Empty), Is.EqualTo(string.Empty));

            Assert.That(service.TryGet(new TextKey("Ui", "NeverRecorded"), out var missingVal), Is.False);
            Assert.That(missingVal, Is.EqualTo(string.Empty));
            Assert.That(service.TryGet(TextKey.Empty, out var emptyVal), Is.False);
            Assert.That(emptyVal, Is.EqualTo(string.Empty));
            Assert.That(service.RecordedMissingKeys, Has.No.Member(new TextKey("Ui", "NeverRecorded")));
            Assert.That(service.RecordedMissingKeys, Has.Count.EqualTo(2));

            service.ClearRecordedMissingKeys();
            Assert.That(service.RecordedMissingKeys, Is.Empty);
        }

        [Test]
        public async Task ReferenceCounting_ReleasesOnlyAfterAllScopesDisposedAndIgnoresDoubleDispose()
        {
            var options = new LocalizationOptions
            {
                DefaultLocale = "en",
                FallbackLocale = "en",
                LogMissingKeyWarning = false,
            };
            var source = TextTableData.FromEntries(
                "Battle",
                LocaleCode.Parse("en"),
                new Dictionary<string, string> { ["Attack"] = "Attack" }
            );
            var tracker = new CountingLoader(source);

            using var service = LocalizationService.Create(options).WithLoader(tracker).Build();

            var scope1 = await service.LoadTableAsync("Battle");
            var scope2 = await service.LoadTableAsync("Battle");

            Assert.That(scope1.TableId, Is.EqualTo("Battle"));
            Assert.That(scope1.IsDisposed, Is.False);
            Assert.That(tracker.SourceLoadCount, Is.EqualTo(1));
            Assert.That(service.IsTableLoaded("Battle"), Is.True);
            Assert.That(service.GetLoadedTableIds(), Is.EqualTo(_expectedBattleTableIds));

            scope1.Dispose();
            scope1.Dispose();
            Assert.That(scope1.IsDisposed, Is.True);
            Assert.That(service.IsTableLoaded("Battle"), Is.True);
            Assert.That(tracker.ReleasedCalls, Is.Empty);

            scope2.Dispose();
            Assert.That(scope2.IsDisposed, Is.True);
            Assert.That(service.IsTableLoaded("Battle"), Is.False);
            Assert.That(tracker.ReleasedCalls, Is.EqualTo(new[] { ("Battle", (LocaleCode?)null) }));
        }

        [Test]
        public async Task ServiceDispose_ReleasesAllLoadedTablesAndTranslations()
        {
            var options = new LocalizationOptions
            {
                DefaultLocale = "en-US",
                FallbackLocale = "en",
                LogMissingKeyWarning = false,
            };
            var source = TextTableData.FromEntries(
                "Shop",
                LocaleCode.Parse("ja"),
                new Dictionary<string, string> { ["Buy"] = "購入" }
            );
            var enUs = TextTableData.FromEntries(
                "Shop",
                LocaleCode.Parse("en-US"),
                new Dictionary<string, string> { ["Buy"] = "Buy" }
            );
            var tracker = new CountingLoader(
                source,
                new Dictionary<LocaleCode, TextTableData> { [LocaleCode.Parse("en-US")] = enUs }
            );

            var service = LocalizationService.Create(options).WithLoader(tracker).Build();
            var scope = await service.LoadTableAsync("Shop");

            service.Dispose();
            service.Dispose();

            Assert.That(tracker.ReleasedCalls, Does.Contain(("Shop", (LocaleCode?)LocaleCode.Parse("en-US"))));
            Assert.That(tracker.ReleasedCalls, Does.Contain(("Shop", (LocaleCode?)null)));

            var countAfterDispose = tracker.ReleasedCalls.Count;
            scope.Dispose();
            Assert.That(tracker.ReleasedCalls.Count, Is.EqualTo(countAfterDispose));
            Assert.ThrowsAsync<ObjectDisposedException>(async () => await service.LoadTableAsync("Shop"));
            Assert.ThrowsAsync<ObjectDisposedException>(async () =>
                await service.SetLocaleAsync(LocaleCode.Parse("ja"))
            );
        }

        private sealed class CountingLoader : ITextTableDataLoader
        {
            private readonly TextTableData _source;
            private readonly Dictionary<LocaleCode, TextTableData> _translations;

            public int SourceLoadCount { get; private set; }

            public List<(string TableId, LocaleCode? Locale)> ReleasedCalls { get; } = new();

            public CountingLoader(TextTableData source, Dictionary<LocaleCode, TextTableData>? translations = null)
            {
                _source = source;
                _translations = translations ?? new Dictionary<LocaleCode, TextTableData>();
            }

            public ValueTask<TextTableData?> LoadSourceTableAsync(
                string tableId,
                CancellationToken cancellationToken = default
            )
            {
                SourceLoadCount++;
                return new ValueTask<TextTableData?>(_source);
            }

            public ValueTask<TextTableData?> LoadTranslationTableAsync(
                string tableId,
                LocaleCode locale,
                CancellationToken cancellationToken = default
            )
            {
                _translations.TryGetValue(locale, out var table);
                return new ValueTask<TextTableData?>(table);
            }

            public void ReleaseTable(string tableId, LocaleCode? locale = null)
            {
                ReleasedCalls.Add((tableId, locale));
            }
        }
    }
}
