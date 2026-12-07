using System;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Logging.UI;
using UnityKits.UI.Testing;

namespace UnityKits.Logging.Tests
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
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Information);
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
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var root = _root!;
            using var tree = LogViewerVisualTree.BuildInto(root, model, static () => { });
            tree.SetVisible(true);

            var levelButton = root.Q<Button>(LogViewerVisualTree.LevelButtonName);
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
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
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

        [Test]
        public void BuildInto_FormatsLevelTagsToFixedFourCharacterBrackets_AndAssignsSeverityClasses()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var now = DateTimeOffset.Now;
            buffer.Add(new LogEntry(now, LogLevel.Trace, "App.Core", "trace msg"));
            buffer.Add(new LogEntry(now, LogLevel.Debug, "App.Core", "debug msg"));
            buffer.Add(new LogEntry(now, LogLevel.Information, "App.Core", "info msg"));
            buffer.Add(new LogEntry(now, LogLevel.Warning, "App.Core", "warn msg"));
            buffer.Add(new LogEntry(now, LogLevel.Error, "App.Core", "error msg"));
            buffer.Add(new LogEntry(now, LogLevel.Critical, "App.Core", "critical msg"));
            buffer.Add(
                new LogEntry(
                    now,
                    LogLevel.Information,
                    "App.Core",
                    "info with exception",
                    new InvalidOperationException("ex")
                )
            );

            var root = _root!;
            using var tree = LogViewerVisualTree.BuildInto(root, model, static () => { });
            tree.SetVisible(true);

            var body = root.Q<VisualElement>(LogViewerVisualTree.BodyContainerName);
            Assert.That(body, Is.Not.Null);
            Assert.That(body!.childCount, Is.EqualTo(7));

            var expectedTags = new[] { "[TRCE]", "[DBUG]", "[INFO]", "[WARN]", "[FAIL]", "[CRIT]", "[INFO]" };
            for (var i = 0; i < expectedTags.Length; i++)
            {
                var levelLabel = body[i].Q<Label>("Level");
                Assert.That(levelLabel, Is.Not.Null);
                Assert.That(levelLabel!.text, Is.EqualTo(expectedTags[i]));
                Assert.That(levelLabel.text.Length, Is.EqualTo(6));
            }

            Assert.That(body[0].ClassListContains(LogViewerVisualTree.TraceRowClassName), Is.True);
            Assert.That(body[1].ClassListContains(LogViewerVisualTree.DebugRowClassName), Is.True);
            Assert.That(body[2].ClassListContains(LogViewerVisualTree.InfoRowClassName), Is.True);
            Assert.That(body[3].ClassListContains(LogViewerVisualTree.WarningRowClassName), Is.True);
            Assert.That(body[4].ClassListContains(LogViewerVisualTree.ErrorRowClassName), Is.True);
            Assert.That(body[5].ClassListContains(LogViewerVisualTree.ErrorRowClassName), Is.True);
            Assert.That(body[5].ClassListContains(LogViewerVisualTree.CriticalRowClassName), Is.True);
            Assert.That(body[6].ClassListContains(LogViewerVisualTree.ErrorRowClassName), Is.True);
            Assert.That(body[6].Q<Label>("Exception")?.text, Does.Contain("InvalidOperationException"));
        }

        [Test]
        public void BuildInto_HasZeroLayoutViolationsAcrossStandardResolutions()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var now = DateTimeOffset.Now;
            buffer.Add(
                new LogEntry(now.AddSeconds(-30), LogLevel.Information, "App.Startup", "アプリケーションを起動しました")
            );
            buffer.Add(
                new LogEntry(
                    now.AddSeconds(-20),
                    LogLevel.Warning,
                    "Example.Network",
                    "サーバー応答が遅延しています: 842ms"
                )
            );
            buffer.Add(
                new LogEntry(
                    now.AddSeconds(-10),
                    LogLevel.Error,
                    "Example.Network",
                    "接続がタイムアウトしました。長いメッセージが折り返されて見切れないか確認します。",
                    new InvalidOperationException("sample exception")
                )
            );

            foreach (Vector2Int resolution in UiLayoutTestHarness.StandardResolutions)
            {
                using var harness = new UiLayoutTestHarness(resolution);
                using var tree = LogViewerVisualTree.BuildInto(
                    harness.Root,
                    model,
                    static () => { },
                    UiLayoutTestHarness.TryGetOsFontDefinition()
                );
                tree.SetVisible(true);

                var violations = harness.Scan();
                Assert.That(
                    violations,
                    Is.Empty,
                    UiLayoutScanner.FormatReport("LogViewer", resolution.x, resolution.y, violations)
                );
            }
        }

        private static void SendSubmit(Button button)
        {
            using var evt = NavigationSubmitEvent.GetPooled();
            evt.target = button;
            button.SendEvent(evt);
        }
    }
}
