using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace UnityKits.Localization.Tests.EditMode
{
    public sealed class FontSelectionTests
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
        public async Task TryGetFont_SelectsLocaleSpecificThenParentThenDefaultFallback()
        {
            var jaFont = CreateFontAsset("JaFont");
            var zhFont = CreateFontAsset("ZhFont");
            var fallbackGlyphFont = CreateFontAsset("EmojiFallback");
            var defaultFont = CreateFontAsset("DefaultFont");

            var settings = ScriptableObject.CreateInstance<LocalizationSettings>();
            settings.DefaultLocale = "ja";
            settings.FallbackLocale = "en";
            settings.LogMissingKeyWarning = false;
            settings.DefaultFont = new LocaleFontEntry(string.Empty, defaultFont);
            settings.LocaleFonts.Add(
                new LocaleFontEntry("ja", jaFont, fallbackFontAssets: new[] { fallbackGlyphFont })
            );
            settings.LocaleFonts.Add(new LocaleFontEntry("zh", zhFont));
            _createdObjects.Add(settings);

            using var service = LocalizationService.Create(settings).Build();

            Assert.That(service.TryGetFont(out var resolvedJa), Is.True);
            Assert.That(resolvedJa.FontAsset, Is.SameAs(jaFont));
            Assert.That(resolvedJa.MatchedLocale, Is.EqualTo(LocaleCode.Parse("ja")));
            Assert.That(resolvedJa.FallbackFontAssets.Count, Is.EqualTo(1));
            Assert.That(resolvedJa.FallbackFontAssets[0], Is.SameAs(fallbackGlyphFont));

            await service.SetLocaleAsync(LocaleCode.Parse("zh-Hans-CN"));
            Assert.That(service.TryGetFont(out var resolvedZh), Is.True);
            Assert.That(resolvedZh.FontAsset, Is.SameAs(zhFont));
            Assert.That(resolvedZh.MatchedLocale, Is.EqualTo(LocaleCode.Parse("zh")));

            await service.SetLocaleAsync(LocaleCode.Parse("fr"));
            Assert.That(service.TryGetFont(out var resolvedFr), Is.True);
            Assert.That(resolvedFr.FontAsset, Is.SameAs(defaultFont));
            Assert.That(resolvedFr.MatchedLocale, Is.EqualTo(LocaleCode.Empty));
        }

        [Test]
        public async Task BindLocalizedFont_SwitchesElementFontDefinitionOnLocaleChange()
        {
            var jaFont = CreateFontAsset("JaFont");
            var enFont = CreateFontAsset("EnFont");

            var settings = ScriptableObject.CreateInstance<LocalizationSettings>();
            settings.DefaultLocale = "ja";
            settings.FallbackLocale = "en";
            settings.LogMissingKeyWarning = false;
            settings.LocaleFonts.Add(new LocaleFontEntry("ja", jaFont));
            settings.LocaleFonts.Add(new LocaleFontEntry("en", enFont));
            _createdObjects.Add(settings);

            using var service = LocalizationService.Create(settings).Build();
            var label = new Label();

            using var fontBinding = label.BindLocalizedFont(service);
            Assert.That(label.style.unityFontDefinition.value.fontAsset, Is.SameAs(jaFont));

            await service.SetLocaleAsync(LocaleCode.Parse("en"));
            Assert.That(label.style.unityFontDefinition.value.fontAsset, Is.SameAs(enFont));
        }

        [Test]
        public async Task BindLocalizedFont_ClearsToStyleKeywordNullWhenNoFontConfigured()
        {
            var jaFont = CreateFontAsset("JaOnlyFont");

            var settings = ScriptableObject.CreateInstance<LocalizationSettings>();
            settings.DefaultLocale = "ja";
            settings.FallbackLocale = "fr";
            settings.LogMissingKeyWarning = false;
            settings.LocaleFonts.Add(new LocaleFontEntry("ja", jaFont));
            _createdObjects.Add(settings);

            using var service = LocalizationService.Create(settings).Build();
            var label = new Label();

            using var fontBinding = label.BindLocalizedFont(service);
            Assert.That(label.style.unityFontDefinition.value.fontAsset, Is.SameAs(jaFont));

            await service.SetLocaleAsync(LocaleCode.Parse("de"));
            Assert.That(label.style.unityFontDefinition.keyword, Is.EqualTo(StyleKeyword.Null));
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
