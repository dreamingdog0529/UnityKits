using System;
using System.Collections;
using System.Threading.Tasks;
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
        private static readonly DateTimeOffset FixedTimestamp = new(2026, 4, 1, 12, 34, 56, TimeSpan.FromHours(9));

        [UnityTest]
        public IEnumerator Show_DisplaysOnlyEntriesMatchingFilters()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Information);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Debug, "Example.Audio", "デバッグ詳細"));
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "Example.Audio", "表示される情報"));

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
                if (gameObject != null)
                {
                    UnityEngine.Object.Destroy(gameObject);
                }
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
                    FixedTimestamp,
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
                if (gameObject != null)
                {
                    UnityEngine.Object.Destroy(gameObject);
                }
            }

            yield return null;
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
                if (gameObject != null)
                {
                    UnityEngine.Object.Destroy(gameObject);
                }
            }

            yield return null;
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
                    new LogViewerViewOptions { PanelSettings = externalSettings, SortingOrder = 2222 }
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

            yield return null;
        }

        [UnityTest]
        public IEnumerator Initialize_WithExternalPanelSettingsAndNullSortingOrder_PreservesExternalSortingOrder()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var externalSettings = ScriptableObject.CreateInstance<PanelSettings>();
            externalSettings.sortingOrder = 1234;
            var gameObject = new GameObject("LogViewerViewPreserveSortingOrderTests", typeof(LogViewerView));
            try
            {
                var view = gameObject.GetComponent<LogViewerView>();
                view.Initialize(model, new LogViewerViewOptions { PanelSettings = externalSettings });

                Assert.That(externalSettings.sortingOrder, Is.EqualTo(1234));
                Assert.That(view.SortingOrder, Is.EqualTo(1234));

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

            yield return null;
        }

        [UnityTest]
        public IEnumerator Initialize_NullOrDoubleInitialize_ThrowsExpectedExceptions()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var gameObject = new GameObject("LogViewerViewInitErrorTests", typeof(LogViewerView));
            try
            {
                var view = gameObject.GetComponent<LogViewerView>();

                Assert.Throws<ArgumentNullException>(() => view.Initialize(null!));

                view.Initialize(model);
                Assert.Throws<InvalidOperationException>(() => view.Initialize(model));
                yield return null;
            }
            finally
            {
                if (gameObject != null)
                {
                    UnityEngine.Object.Destroy(gameObject);
                }
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator ShowHideToggle_BeforeInitialize_AreNoOps()
        {
            var gameObject = new GameObject("LogViewerViewPreInitTests", typeof(LogViewerView));
            try
            {
                var view = gameObject.GetComponent<LogViewerView>();

                Assert.DoesNotThrow(() => view.Show());
                Assert.That(view.IsVisible, Is.False);

                Assert.DoesNotThrow(() => view.Hide());
                Assert.That(view.IsVisible, Is.False);

                Assert.DoesNotThrow(() => view.Toggle());
                Assert.That(view.IsVisible, Is.False);

                yield return null;
            }
            finally
            {
                if (gameObject != null)
                {
                    UnityEngine.Object.Destroy(gameObject);
                }
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator CloseButton_HidesView_AndToggleShowsItAgain()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var gameObject = new GameObject("LogViewerViewCloseToggleTests", typeof(LogViewerView));
            try
            {
                var view = gameObject.GetComponent<LogViewerView>();
                view.Initialize(model);
                view.Show();
                yield return null;

                Assert.That(view.IsVisible, Is.True);

                var closeButton = view.RootVisualElement?.Q<Button>(LogViewerVisualTree.CloseButtonName);
                Assert.That(closeButton, Is.Not.Null);

                using (var evt = NavigationSubmitEvent.GetPooled())
                {
                    evt.target = closeButton;
                    closeButton!.SendEvent(evt);
                }

                Assert.That(view.IsVisible, Is.False);

                view.Toggle();
                Assert.That(view.IsVisible, Is.True);
            }
            finally
            {
                if (gameObject != null)
                {
                    UnityEngine.Object.Destroy(gameObject);
                }
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator WorkerThreadBufferAdd_FlushesOnUpdate()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var gameObject = new GameObject("LogViewerViewWorkerUpdateTests", typeof(LogViewerView));
            try
            {
                var view = gameObject.GetComponent<LogViewerView>();
                view.Initialize(model);
                view.Show();
                yield return null;

                var addTask = Task.Run(() =>
                    buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "App.Worker", "非同期ログ"))
                );
                while (!addTask.IsCompleted)
                {
                    yield return null;
                }

                addTask.GetAwaiter().GetResult();

                // Update() による FlushPendingRefresh() 実行を 1 フレーム待つ
                yield return null;

                var body = view.RootVisualElement?.Q<VisualElement>(LogViewerVisualTree.BodyContainerName);
                Assert.That(body, Is.Not.Null);
                Assert.That(body!.childCount, Is.EqualTo(1));
                Assert.That(body[0].Q<Label>("Message")?.text, Is.EqualTo("非同期ログ"));
                Assert.That(view.DisplayedText, Does.Contain("非同期ログ"));
            }
            finally
            {
                if (gameObject != null)
                {
                    UnityEngine.Object.Destroy(gameObject);
                }
            }

            yield return null;
        }
    }
}
