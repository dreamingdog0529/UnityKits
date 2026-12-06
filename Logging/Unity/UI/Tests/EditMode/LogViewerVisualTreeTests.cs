using System;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Logging.UI.Tests
{
    public sealed class LogViewerVisualTreeTests
    {
        private GameObject? _host;
        private PanelSettings? _panelSettings;
        private VisualElement? _root;

        [SetUp]
        public void SetUp()
        {
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _host = new GameObject("LogViewerVisualTreeTestsHost");
            var document = _host.AddComponent<UIDocument>();
            document.panelSettings = _panelSettings;
            _root = document.rootVisualElement;
        }

        [TearDown]
        public void TearDown()
        {
            if (_host != null)
            {
                UnityEngine.Object.DestroyImmediate(_host);
                _host = null;
            }

            if (_panelSettings != null)
            {
                UnityEngine.Object.DestroyImmediate(_panelSettings);
                _panelSettings = null;
            }

            _root = null;
        }

        [Test]
        public void BuildInto_DisplaysOnlyEntriesMatchingFilters()
        {
            using var buffer = new LogBuffer();
            using var filter = new LogLevelFilter(LogLevel.Information);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(new LogEntry(DateTimeOffset.Now, LogLevel.Debug, "Example.Audio", "デバッグ詳細"));
            buffer.Add(new LogEntry(DateTimeOffset.Now, LogLevel.Information, "Example.Audio", "表示される情報"));

            var root = _root!;
            using var tree = LogViewerVisualTree.BuildInto(root, model, static () => { });
            tree.SetVisible(true);

            Assert.That(tree.IsVisible, Is.True);
            Assert.That(tree.DisplayedText, Does.Contain("表示される情報"));
            Assert.That(tree.DisplayedText, Does.Not.Contain("デバッグ詳細"));
        }

        [Test]
        public void BuildInto_FormatsExceptionIntoDisplayedText()
        {
            using var buffer = new LogBuffer();
            using var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(new LogEntry(DateTimeOffset.Now, LogLevel.Error, "Example.Audio", "再生に失敗", new InvalidOperationException("boom")));

            var root = _root!;
            using var tree = LogViewerVisualTree.BuildInto(root, model, static () => { });
            tree.SetVisible(true);

            Assert.That(tree.DisplayedText, Does.Contain("再生に失敗"));
            Assert.That(tree.DisplayedText, Does.Contain("InvalidOperationException"));
            Assert.That(tree.DisplayedText, Does.Contain("boom"));
        }

        [Test]
        public void LevelCycleButton_ExcludesNoneAndRecoversFromNoneToTrace()
        {
            using var buffer = new LogBuffer();
            using var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var root = _root!;
            using var tree = LogViewerVisualTree.BuildInto(root, model, static () => { });
            tree.SetVisible(true);

            var levelButton = root.Q<Button>(LogViewerVisualTree.LevelButtonName);
            Assert.That(levelButton, Is.Not.Null);

            var expectedSequence = new[] { LogLevel.Debug, LogLevel.Information, LogLevel.Warning, LogLevel.Error, LogLevel.Critical, LogLevel.Trace };

            foreach (var expected in expectedSequence)
            {
                SendSubmit(levelButton!);
                Assert.That(filter.MinimumLevel, Is.EqualTo(expected));
            }

            filter.MinimumLevel = LogLevel.None;
            SendSubmit(levelButton!);
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Trace));
        }

        [Test]
        public void CategoryClearCloseButtons_UpdateModelAndInvokeCallback()
        {
            using var buffer = new LogBuffer();
            using var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(new LogEntry(DateTimeOffset.Now, LogLevel.Information, "Example.Audio", "A"));
            buffer.Add(new LogEntry(DateTimeOffset.Now, LogLevel.Information, "Example.Input", "B"));

            var closed = false;
            var root = _root!;
            using var tree = LogViewerVisualTree.BuildInto(root, model, () => closed = true);
            tree.SetVisible(true);

            var categoryButton = root.Q<Button>(LogViewerVisualTree.CategoryButtonName);
            var clearButton = root.Q<Button>(LogViewerVisualTree.ClearButtonName);
            var closeButton = root.Q<Button>(LogViewerVisualTree.CloseButtonName);

            Assert.That(categoryButton, Is.Not.Null);
            Assert.That(clearButton, Is.Not.Null);
            Assert.That(closeButton, Is.Not.Null);

            SendSubmit(categoryButton!);
            Assert.That(model.CategoryFilter, Is.EqualTo("Example.Audio"));

            SendSubmit(categoryButton!);
            Assert.That(model.CategoryFilter, Is.EqualTo("Example.Input"));

            SendSubmit(categoryButton!);
            Assert.That(model.CategoryFilter, Is.EqualTo(string.Empty));

            SendSubmit(clearButton!);
            Assert.That(tree.DisplayedText, Is.Empty);

            SendSubmit(closeButton!);
            Assert.That(closed, Is.True);
        }

        private static void SendSubmit(Button button)
        {
            using var evt = NavigationSubmitEvent.GetPooled();
            evt.target = button;
            button.SendEvent(evt);
        }
    }
}
