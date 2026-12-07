using System;
using System.Collections;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using UnityKits.Logging.UI;

namespace UnityKits.Logging.Tests
{
    public sealed class LogViewerViewTests
    {
        [UnityTest]
        public IEnumerator Show_DisplaysOnlyEntriesMatchingFilters()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Information);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(new LogEntry(DateTimeOffset.Now, LogLevel.Debug, "Example.Audio", "デバッグ詳細"));
            buffer.Add(new LogEntry(DateTimeOffset.Now, LogLevel.Information, "Example.Audio", "表示される情報"));

            var gameObject = new GameObject("LogViewerViewTests", typeof(LogViewerView));
            PanelSettings? ownedSettings = null;
            try
            {
                var view = gameObject.GetComponent<LogViewerView>();
                view.Initialize(model);
                ownedSettings = view.ActivePanelSettings;
                Assert.That(view.OwnsPanelSettings, Is.True);
                Assert.That(ownedSettings, Is.Not.Null);
                Assert.That(view.SortingOrder, Is.EqualTo(LogViewerView.DefaultSortingOrder));
                Assert.That(ownedSettings!.sortingOrder, Is.EqualTo(LogViewerView.DefaultSortingOrder));

                view.SortingOrder = 2100;
                Assert.That(ownedSettings.sortingOrder, Is.EqualTo(2100));

                view.Show();
                yield return null;

                Assert.That(view.IsVisible, Is.True);
                Assert.That(view.DisplayedText, Does.Contain("表示される情報"));
                Assert.That(view.DisplayedText, Does.Not.Contain("デバッグ詳細"));

                view.Toggle();
                Assert.That(view.IsVisible, Is.False);
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }

            yield return null;
            Assert.That(ownedSettings == null, Is.True);
        }

        [UnityTest]
        public IEnumerator Show_FormatsExceptionIntoDisplayedText()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(
                new LogEntry(
                    DateTimeOffset.Now,
                    LogLevel.Error,
                    "Example.Audio",
                    "再生に失敗",
                    new InvalidOperationException("boom")
                )
            );

            var gameObject = new GameObject("LogViewerViewExceptionTests", typeof(LogViewerView));
            try
            {
                var view = gameObject.GetComponent<LogViewerView>();
                view.Initialize(model);
                view.Show();
                yield return null;

                Assert.That(view.DisplayedText, Does.Contain("再生に失敗"));
                Assert.That(view.DisplayedText, Does.Contain("InvalidOperationException"));
                Assert.That(view.DisplayedText, Does.Contain("boom"));
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        [UnityTest]
        public IEnumerator LevelCycleButton_ExcludesNoneAndRecoversFromNoneToTrace()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var gameObject = new GameObject("LogViewerViewCycleTests", typeof(LogViewerView));
            try
            {
                var view = gameObject.GetComponent<LogViewerView>();
                view.Initialize(model);
                view.Show();
                yield return null;

                var levelButton = view.RootVisualElement?.Q<Button>(LogViewerVisualTree.LevelButtonName);
                Assert.That(levelButton, Is.Not.Null);

                var expectedSequence = new[]
                {
                    LogLevel.Debug,
                    LogLevel.Information,
                    LogLevel.Warning,
                    LogLevel.Error,
                    LogLevel.Critical,
                    LogLevel.Trace,
                };
                foreach (var expected in expectedSequence)
                {
                    using var evt = NavigationSubmitEvent.GetPooled();
                    evt.target = levelButton;
                    levelButton!.SendEvent(evt);
                    Assert.That(filter.MinimumLevel, Is.EqualTo(expected));
                }

                filter.MinimumLevel = LogLevel.None;
                using (var evt = NavigationSubmitEvent.GetPooled())
                {
                    evt.target = levelButton;
                    levelButton!.SendEvent(evt);
                }

                Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Trace));
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        [UnityTest]
        public IEnumerator Initialize_WithExternalPanelSettings_DoesNotDestroyExternalAssetOnDestroy()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var externalSettings = ScriptableObject.CreateInstance<PanelSettings>();
            var gameObject = new GameObject("LogViewerViewExternalPanelTests", typeof(LogViewerView));
            try
            {
                var view = gameObject.GetComponent<LogViewerView>();
                view.Initialize(
                    model,
                    new LogViewerViewOptions().WithPanelSettings(externalSettings).WithSortingOrder(2222)
                );
                Assert.That(view.OwnsPanelSettings, Is.False);
                Assert.That(view.ActivePanelSettings, Is.SameAs(externalSettings));
                Assert.That(externalSettings.sortingOrder, Is.EqualTo(2222));

                UnityEngine.Object.Destroy(gameObject);
                yield return null;

                Assert.That(externalSettings != null, Is.True);
            }
            finally
            {
                if (gameObject != null)
                {
                    UnityEngine.Object.Destroy(gameObject);
                }

                if (externalSettings != null)
                {
                    UnityEngine.Object.Destroy(externalSettings);
                }
            }
        }
    }
}
