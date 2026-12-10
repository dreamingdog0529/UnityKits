using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace UnityKits.Localization.Tests
{
    [TestFixture]
    public sealed class LocalizationServiceTests
    {
        [Test]
        public async Task LoadFormatAndSwitchLocale_UpdatesValuesAndNotifiesSubscribers()
        {
            var options = new LocalizationOptions
            {
                DefaultLocale = "ja",
                FallbackLocale = "en",
                LogMissingKeyWarning = false,
            };
            var loader = new InMemoryTextTableDataLoader()
                .AddSource(
                    "UiCommon",
                    LocaleCode.Parse("ja"),
                    new Dictionary<string, string>
                    {
                        ["Confirm"] = "決定",
                        ["Items"] = "{count, plural, other {# 個}}",
                        ["Multi"] = "{a}-{b}-{c}-{d}",
                    }
                )
                .AddTranslation(
                    "UiCommon",
                    LocaleCode.Parse("en"),
                    new Dictionary<string, string>
                    {
                        ["Confirm"] = "Confirm",
                        ["Items"] = "{count, plural, one {# item} other {# items}}",
                    }
                );

            using var service = LocalizationService.Create(options).WithLoader(loader).Build();
            using var scope = await service.LoadTableAsync("UiCommon");

            var confirmKey = new TextKey("UiCommon", "Confirm");
            var itemsKey = new TextKey("UiCommon", "Items");
            var multiKey = new TextKey("UiCommon", "Multi");

            Assert.That(service.Get(confirmKey), Is.EqualTo("決定"));
            Assert.That(service.TryGet(confirmKey, out var tried), Is.True);
            Assert.That(tried, Is.EqualTo("決定"));
            Assert.That(service.Format(itemsKey, ("count", 3)), Is.EqualTo("3 個"));
            Assert.That(service.Format(multiKey, ("a", 1), ("b", 2), ("c", 3), ("d", 4)), Is.EqualTo("1-2-3-4"));

            var notified = new List<LocaleCode>();
            service.LocaleChanged += code => notified.Add(code);

            await service.SetLocaleAsync(LocaleCode.Parse("ja"));
            Assert.That(notified, Is.Empty);

            await service.SetLocaleAsync(LocaleCode.Parse("en"));

            Assert.That(service.CurrentLocale, Is.EqualTo(LocaleCode.Parse("en")));
            Assert.That(service.Get(confirmKey), Is.EqualTo("Confirm"));
            Assert.That(service.Format(itemsKey, ("count", 1)), Is.EqualTo("1 item"));
            Assert.That(notified, Is.EqualTo(new[] { LocaleCode.Parse("en") }));

            service.IsPseudoLocalizationEnabled = true;
            Assert.That(service.Get(confirmKey), Does.StartWith("["));
            Assert.That(notified, Is.EqualTo(new[] { LocaleCode.Parse("en"), LocaleCode.Parse("en") }));
        }

        [Test]
        public async Task SetLocaleAsync_WhenLoaderFails_RollsBackToPreviousLocaleAndReleasesPartialLoads()
        {
            var options = new LocalizationOptions
            {
                DefaultLocale = "ja",
                FallbackLocale = "en",
                LogMissingKeyWarning = false,
            };
            var sourceA = TextTableData.FromEntries(
                "A",
                LocaleCode.Parse("ja"),
                new Dictionary<string, string> { ["Title"] = "タイトルA" }
            );
            var sourceB = TextTableData.FromEntries(
                "B",
                LocaleCode.Parse("ja"),
                new Dictionary<string, string> { ["Title"] = "タイトルB" }
            );
            var frA = TextTableData.FromEntries(
                "A",
                LocaleCode.Parse("fr"),
                new Dictionary<string, string> { ["Title"] = "Titre A" }
            );

            var loader = new FaultyLoader(
                new Dictionary<string, TextTableData> { ["A"] = sourceA, ["B"] = sourceB },
                new Dictionary<(string, LocaleCode), TextTableData> { [("A", LocaleCode.Parse("fr"))] = frA },
                failOn: ("B", LocaleCode.Parse("fr"))
            );

            using var service = LocalizationService.Create(options).WithLoader(loader).Build();
            using var scopeA = await service.LoadTableAsync("A");
            using var scopeB = await service.LoadTableAsync("B");

            var notified = false;
            service.LocaleChanged += _ => notified = true;

            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await service.SetLocaleAsync(LocaleCode.Parse("fr"))
            );

            Assert.That(notified, Is.False);
            Assert.That(service.CurrentLocale, Is.EqualTo(LocaleCode.Parse("ja")));
            Assert.That(service.Get(new TextKey("A", "Title")), Is.EqualTo("タイトルA"));
            Assert.That(service.Get(new TextKey("B", "Title")), Is.EqualTo("タイトルB"));
            Assert.That(loader.ReleasedCalls, Does.Contain(("A", (LocaleCode?)LocaleCode.Parse("fr"))));
        }

        [Test]
        public void LoadTableAsync_WhenTranslationFails_ReleasesAlreadyLoadedSourceAndTranslations()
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

            var loader = new FaultyLoader(
                new Dictionary<string, TextTableData> { ["Shop"] = source },
                new Dictionary<(string, LocaleCode), TextTableData> { [("Shop", LocaleCode.Parse("en-US"))] = enUs },
                failOn: ("Shop", LocaleCode.Parse("en"))
            );

            using var service = LocalizationService.Create(options).WithLoader(loader).Build();

            Assert.ThrowsAsync<InvalidOperationException>(async () => await service.LoadTableAsync("Shop"));

            Assert.That(service.IsTableLoaded("Shop"), Is.False);
            Assert.That(loader.ReleasedCalls, Does.Contain(("Shop", (LocaleCode?)null)));
            Assert.That(loader.ReleasedCalls, Does.Contain(("Shop", (LocaleCode?)LocaleCode.Parse("en-US"))));
        }

        [Test]
        public async Task TryGetFontId_ResolvesExactThenParentThenDefaultFontId()
        {
            var options = new LocalizationOptions
            {
                DefaultLocale = "zh-Hant-TW",
                FallbackLocale = "en",
                DefaultFontId = "font-default",
                LogMissingKeyWarning = false,
            };
            options.LocaleFontIds["zh-Hant-TW"] = "font-zh-tw";
            options.LocaleFontIds["zh"] = "font-zh";
            options.LocaleFontIds["ja"] = "font-ja";

            using var service = LocalizationService.Create(options).Build();

            Assert.That(service.TryGetFontId(out var currentFont), Is.True);
            Assert.That(currentFont, Is.EqualTo(new ResolvedFontId(LocaleCode.Parse("zh-Hant-TW"), "font-zh-tw")));
            Assert.That(currentFont.HasFont, Is.True);
            Assert.That(currentFont.ToString(), Is.EqualTo("zh-Hant-TW:font-zh-tw"));

            Assert.That(service.TryGetFontId(LocaleCode.Parse("zh-Hans-CN"), out var parentFont), Is.True);
            Assert.That(parentFont, Is.EqualTo(new ResolvedFontId(LocaleCode.Parse("zh"), "font-zh")));

            Assert.That(service.TryGetFontId(LocaleCode.Parse("fr-FR"), out var defaultFont), Is.True);
            Assert.That(defaultFont.MatchedLocale.IsEmpty, Is.True);
            Assert.That(defaultFont.FontId, Is.EqualTo("font-default"));

            await service.SetLocaleAsync(LocaleCode.Parse("ja"));
            Assert.That(service.TryGetFontId(out var switchedFont), Is.True);
            Assert.That(switchedFont, Is.EqualTo(new ResolvedFontId(LocaleCode.Parse("ja"), "font-ja")));
        }

        [Test]
        public void TryGetFontId_WhenNoFontConfigured_ReturnsFalse()
        {
            var options = new LocalizationOptions
            {
                DefaultLocale = "en",
                FallbackLocale = "en",
                LogMissingKeyWarning = false,
            };

            using var service = LocalizationService.Create(options).Build();

            Assert.That(service.TryGetFontId(out var font), Is.False);
            Assert.That(font.HasFont, Is.False);
            Assert.That(font.ToString(), Is.EqualTo(string.Empty));
        }

        [Test]
        public async Task LoggerInjection_LogsMissingKeyWarningOnceAndFormatErrorWithException()
        {
            var logger = new RecordingLogger<LocalizationService>();
            var options = new LocalizationOptions
            {
                DefaultLocale = "en",
                FallbackLocale = "en",
                LogMissingKeyWarning = true,
            };
            var loader = new InMemoryTextTableDataLoader().AddSource(
                "Ui",
                LocaleCode.Parse("en"),
                new Dictionary<string, string> { ["Broken"] = "{count, plural, one {# item}" }
            );

            using var service = LocalizationService.Create(options).WithLoader(loader).WithLogger(logger).Build();
            using var scope = await service.LoadTableAsync("Ui");

            _ = service.Get(new TextKey("Ui", "Missing"));
            _ = service.Get(new TextKey("Ui", "Missing"));
            var formatted = service.Format(new TextKey("Ui", "Broken"), ("count", 1));

            Assert.That(formatted, Is.EqualTo("{count, plural, one {# item}"));
            Assert.That(logger.Warnings, Has.Count.EqualTo(1));
            Assert.That(logger.Warnings[0], Does.Contain("Ui.Missing"));
            Assert.That(logger.Errors, Has.Count.EqualTo(1));
            Assert.That(logger.Errors[0].Exception, Is.Not.Null);
            Assert.That(logger.Errors[0].Message, Does.Contain("Failed to format ICU pattern"));
        }

        [Test]
        public void BuilderAndServiceGuards_ValidateArguments()
        {
            var options = new LocalizationOptions { DefaultLocale = "ja", FallbackLocale = "en" };

            Assert.Throws<ArgumentNullException>(() => LocalizationService.Create(null!));
            Assert.Throws<ArgumentNullException>(() => LocalizationService.Create(options).WithLoader(null!));
            Assert.Throws<ArgumentNullException>(() => LocalizationService.Create(options).WithFormatter(null!));
            Assert.Throws<ArgumentException>(() =>
                LocalizationService.Create(options).WithInitialLocale(LocaleCode.Empty)
            );
            Assert.Throws<ArgumentNullException>(() => LocalizationService.Create(options).WithLogWarning(null!));
            Assert.Throws<ArgumentNullException>(() => LocalizationService.Create(options).WithLogError(null!));

            using var service = LocalizationService.Create(options).WithInitialLocale(LocaleCode.Parse("fr")).Build();

            Assert.That(service.CurrentLocale, Is.EqualTo(LocaleCode.Parse("fr")));
            Assert.ThrowsAsync<ArgumentException>(async () => await service.LoadTableAsync(" "));
            Assert.ThrowsAsync<ArgumentException>(async () => await service.SetLocaleAsync(LocaleCode.Empty));
        }

        private sealed class FaultyLoader : ITextTableDataLoader
        {
            private readonly Dictionary<string, TextTableData> _sources;
            private readonly Dictionary<(string, LocaleCode), TextTableData> _translations;
            private readonly (string TableId, LocaleCode Locale) _failOn;

            public List<(string TableId, LocaleCode? Locale)> ReleasedCalls { get; } = new();

            public FaultyLoader(
                Dictionary<string, TextTableData> sources,
                Dictionary<(string, LocaleCode), TextTableData> translations,
                (string TableId, LocaleCode Locale) failOn
            )
            {
                _sources = sources;
                _translations = translations;
                _failOn = failOn;
            }

            public ValueTask<TextTableData?> LoadSourceTableAsync(
                string tableId,
                CancellationToken cancellationToken = default
            )
            {
                _sources.TryGetValue(tableId, out var table);
                return new ValueTask<TextTableData?>(table);
            }

            public ValueTask<TextTableData?> LoadTranslationTableAsync(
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
                return new ValueTask<TextTableData?>(table);
            }

            public void ReleaseTable(string tableId, LocaleCode? locale = null)
            {
                ReleasedCalls.Add((tableId, locale));
            }
        }

        private sealed class RecordingLogger<T> : ILogger<T>
        {
            public List<string> Warnings { get; } = new();

            public List<(string Message, Exception? Exception)> Errors { get; } = new();

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            )
            {
                var message = formatter(state, exception);
                if (logLevel == LogLevel.Warning)
                {
                    Warnings.Add(message);
                }
                else if (logLevel == LogLevel.Error)
                {
                    Errors.Add((message, exception));
                }
            }
        }
    }
}
