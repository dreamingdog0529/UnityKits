using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Localization.Tests.EditMode
{
    public sealed class FallbackAndScopeTests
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
        public async Task FallbackChain_ResolvesExactThenParentThenFallbackThenSource()
        {
            var settings = ScriptableObject.CreateInstance<LocalizationSettings>();
            settings.DefaultLocale = "en-US";
            settings.FallbackLocale = "en";
            settings.LogMissingKeyWarning = false;
            _createdObjects.Add(settings);

            var source = ScriptableObject.CreateInstance<TextSourceTable>();
            source.TableId = "Menu";
            source.SourceLocale = "ja";
            source.Entries.Add(new TextSourceEntry("Exact", "原文1"));
            source.Entries.Add(new TextSourceEntry("ParentOnly", "原文2"));
            source.Entries.Add(new TextSourceEntry("SourceOnly", "原文3"));
            _createdObjects.Add(source);

            var enUs = ScriptableObject.CreateInstance<TextTranslationTable>();
            enUs.TableId = "Menu";
            enUs.LocaleCode = "en-US";
            enUs.Entries.Add(new TextTranslationEntry("Exact", "Color"));
            _createdObjects.Add(enUs);

            var en = ScriptableObject.CreateInstance<TextTranslationTable>();
            en.TableId = "Menu";
            en.LocaleCode = "en";
            en.Entries.Add(new TextTranslationEntry("Exact", "Colour"));
            en.Entries.Add(new TextTranslationEntry("ParentOnly", "Settings"));
            _createdObjects.Add(en);

            var catalog = ScriptableObject.CreateInstance<TextTableCatalog>();
            catalog.SourceTables.Add(source);
            catalog.TranslationTables.Add(enUs);
            catalog.TranslationTables.Add(en);
            _createdObjects.Add(catalog);

            using var service = LocalizationService.Create(settings).WithDirectCatalog(catalog).Build();
            using var scope = await service.LoadTableAsync("Menu");

            Assert.That(service.Get(new TextKey("Menu", "Exact")), Is.EqualTo("Color"));
            Assert.That(service.Get(new TextKey("Menu", "ParentOnly")), Is.EqualTo("Settings"));
            Assert.That(service.Get(new TextKey("Menu", "SourceOnly")), Is.EqualTo("原文3"));
            Assert.That(service.Get(new TextKey("Menu", "Unknown")), Is.EqualTo("[Menu.Unknown]"));
            Assert.That(service.RecordedMissingKeys, Does.Contain(new TextKey("Menu", "Unknown")));
        }

        [Test]
        public async Task ExplicitFallbackAndMissingKeyBehaviors_HandleCyclesAndWhitespace()
        {
            var settings = ScriptableObject.CreateInstance<LocalizationSettings>();
            settings.DefaultLocale = "zh-Hant-HK";
            settings.FallbackLocale = "en";
            settings.MissingKeyBehavior = MissingKeyBehavior.ReturnKey;
            settings.LogMissingKeyWarning = false;
            settings.SupportedLocales.Add(new LocaleDefinition("zh-Hant-HK", "HK", "zh-Hant"));
            settings.SupportedLocales.Add(new LocaleDefinition("zh-Hant", "TW", "zh-Hant-HK"));
            _createdObjects.Add(settings);

            var source = ScriptableObject.CreateInstance<TextSourceTable>();
            source.TableId = "Ui";
            source.SourceLocale = "ja";
            source.Entries.Add(new TextSourceEntry("WhitespaceTest", "原文"));
            source.Entries.Add(new TextSourceEntry("SourceOnly", "原文のみ"));
            _createdObjects.Add(source);

            var hk = ScriptableObject.CreateInstance<TextTranslationTable>();
            hk.TableId = "Ui";
            hk.LocaleCode = "zh-Hant-HK";
            hk.Entries.Add(new TextTranslationEntry("WhitespaceTest", "   "));
            _createdObjects.Add(hk);

            var tw = ScriptableObject.CreateInstance<TextTranslationTable>();
            tw.TableId = "Ui";
            tw.LocaleCode = "zh-Hant";
            tw.Entries.Add(new TextTranslationEntry("WhitespaceTest", "繁體"));
            _createdObjects.Add(tw);

            var catalog = ScriptableObject.CreateInstance<TextTableCatalog>();
            catalog.SourceTables.Add(source);
            catalog.TranslationTables.Add(hk);
            catalog.TranslationTables.Add(tw);
            _createdObjects.Add(catalog);

            using var service = LocalizationService.Create(settings).WithDirectCatalog(catalog).Build();
            using var scope = await service.LoadTableAsync("Ui");

            var chain = service.BuildFallbackChain(LocaleCode.Parse("zh-Hant-HK"));
            Assert.That(chain, Does.Contain(LocaleCode.Parse("zh-Hant")));
            Assert.That(service.Get(new TextKey("Ui", "WhitespaceTest")), Is.EqualTo("繁體"));
            Assert.That(service.Get(new TextKey("Ui", "SourceOnly")), Is.EqualTo("SourceOnly"));
            Assert.That(service.TryGet(new TextKey("Ui", "NeverRecorded"), out _), Is.False);
            Assert.That(service.RecordedMissingKeys, Has.No.Member(new TextKey("Ui", "NeverRecorded")));
        }

        [Test]
        public async Task ReferenceCounting_ReleasesOnlyAfterAllScopesDisposedAndIgnoresDoubleDispose()
        {
            var settings = ScriptableObject.CreateInstance<LocalizationSettings>();
            settings.DefaultLocale = "en";
            settings.FallbackLocale = "en";
            settings.LogMissingKeyWarning = false;
            _createdObjects.Add(settings);

            var source = ScriptableObject.CreateInstance<TextSourceTable>();
            source.TableId = "Battle";
            source.SourceLocale = "en";
            source.Entries.Add(new TextSourceEntry("Attack", "Attack"));
            _createdObjects.Add(source);

            var tracker = new CountingLoader(source);
            using var service = LocalizationService.Create(settings).WithLoader(tracker).Build();

            var scope1 = await service.LoadTableAsync("Battle");
            var scope2 = await service.LoadTableAsync("Battle");

            Assert.That(tracker.SourceLoadCount, Is.EqualTo(1));
            Assert.That(service.IsTableLoaded("Battle"), Is.True);

            scope1.Dispose();
            scope1.Dispose();
            Assert.That(service.IsTableLoaded("Battle"), Is.True);
            Assert.That(tracker.ReleaseCount, Is.EqualTo(0));

            scope2.Dispose();
            Assert.That(service.IsTableLoaded("Battle"), Is.False);
            Assert.That(tracker.ReleaseCount, Is.EqualTo(1));
        }

        private sealed class CountingLoader : ITextTableLoader
        {
            private readonly TextSourceTable _source;

            public int SourceLoadCount { get; private set; }

            public int ReleaseCount { get; private set; }

            public CountingLoader(TextSourceTable source)
            {
                _source = source;
            }

            public ValueTask<TextSourceTable?> LoadSourceTableAsync(
                string tableId,
                CancellationToken cancellationToken = default
            )
            {
                SourceLoadCount++;
                return new ValueTask<TextSourceTable?>(_source);
            }

            public ValueTask<TextTranslationTable?> LoadTranslationTableAsync(
                string tableId,
                LocaleCode locale,
                CancellationToken cancellationToken = default
            )
            {
                return new ValueTask<TextTranslationTable?>((TextTranslationTable?)null);
            }

            public void ReleaseTable(string tableId, LocaleCode? locale = null)
            {
                ReleaseCount++;
            }
        }
    }
}
