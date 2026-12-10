using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace UnityKits.Localization.Tests.PlayMode
{
    public sealed class LocalizationPlayModeTests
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

        [UnityTest]
        public IEnumerator UiToolkitBinding_UpdatesTextAndFontAndUnbindsOnDetach()
        {
            var jaFont = CreateFontAsset("JaPlayFont");
            var enFont = CreateFontAsset("EnPlayFont");

            var settings = ScriptableObject.CreateInstance<LocalizationSettings>();
            settings.DefaultLocale = "ja";
            settings.FallbackLocale = "en";
            settings.LogMissingKeyWarning = false;
            settings.LocaleFonts.Add(new LocaleFontEntry("ja", jaFont));
            settings.LocaleFonts.Add(new LocaleFontEntry("en", enFont));
            _createdObjects.Add(settings);

            var source = ScriptableObject.CreateInstance<TextSourceTable>();
            source.TableId = "Hud";
            source.SourceLocale = "ja";
            source.Entries.Add(new TextSourceEntry("Greeting", "こんにちは {name}"));
            _createdObjects.Add(source);

            var en = ScriptableObject.CreateInstance<TextTranslationTable>();
            en.TableId = "Hud";
            en.LocaleCode = "en";
            en.Entries.Add(new TextTranslationEntry("Greeting", "Hello {name}"));
            _createdObjects.Add(en);

            var catalog = ScriptableObject.CreateInstance<TextTableCatalog>();
            catalog.SourceTables.Add(source);
            catalog.TranslationTables.Add(en);
            _createdObjects.Add(catalog);

            var panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _createdObjects.Add(panelSettings);

            var go = new GameObject("LocalizationPlayModeTestUI");
            _createdObjects.Add(go);
            var document = go.AddComponent<UIDocument>();
            document.panelSettings = panelSettings;

            yield return null;

            using var service = LocalizationService.Create(settings).WithDirectCatalog(catalog).Build();
            var loadTask = service.LoadTableAsync("Hud").AsTask();
            while (!loadTask.IsCompleted)
            {
                yield return null;
            }

            using var scope = loadTask.GetAwaiter().GetResult();

            var label = new Label();
            document.rootVisualElement.Add(label);
            yield return null;

            var key = new TextKey("Hud", "Greeting");
            using var binding = label.BindLocalizedText(
                service,
                key,
                () => ("name", (object?)"Hero"),
                applyLocaleFont: true
            );

            Assert.That(label.text, Is.EqualTo("こんにちは Hero"));
            Assert.That(label.style.unityFontDefinition.value.fontAsset, Is.SameAs(jaFont));

            var switchTask = service.SetLocaleAsync(LocaleCode.Parse("en")).AsTask();
            while (!switchTask.IsCompleted)
            {
                yield return null;
            }

            switchTask.GetAwaiter().GetResult();
            Assert.That(label.text, Is.EqualTo("Hello Hero"));
            Assert.That(label.style.unityFontDefinition.value.fontAsset, Is.SameAs(enFont));

            document.rootVisualElement.Remove(label);
            yield return null;

            var switchBackTask = service.SetLocaleAsync(LocaleCode.Parse("ja")).AsTask();
            while (!switchBackTask.IsCompleted)
            {
                yield return null;
            }

            switchBackTask.GetAwaiter().GetResult();
            Assert.That(label.text, Is.EqualTo("Hello Hero"));
            Assert.That(label.style.unityFontDefinition.value.fontAsset, Is.SameAs(enFont));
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
