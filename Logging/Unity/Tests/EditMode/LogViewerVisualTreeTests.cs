using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Logging.UI;

namespace UnityKits.Logging.Tests
{
    public sealed class LogViewerVisualTreeTests
    {
        private static readonly DateTimeOffset FixedTimestamp = new(2026, 4, 1, 12, 34, 56, TimeSpan.FromHours(9));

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

            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Debug, "Example.Audio", "デバッグ詳細"));
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "Example.Audio", "表示される情報"));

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
                    FixedTimestamp,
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
        public void BuildInto_PopulatesBodyLabelsDirectly_WithOffsetPreservedTimestamp()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "Example.Audio.Player", "再生開始"));
            buffer.Add(
                new LogEntry(
                    FixedTimestamp.AddSeconds(1),
                    LogLevel.Error,
                    "Example.Input",
                    "入力失敗",
                    new InvalidOperationException("boom")
                )
            );

            var root = _root!;
            using var tree = LogViewerVisualTree.BuildInto(root, model, static () => { });
            tree.SetVisible(true);

            var body = root.Q<VisualElement>(LogViewerVisualTree.BodyContainerName)!;
            Assert.That(body.childCount, Is.EqualTo(2));

            var firstRow = body[0];
            Assert.That(firstRow.Q<Label>("Timestamp")?.text, Is.EqualTo("[12:34:56]"));
            Assert.That(firstRow.Q<Label>("Level")?.text, Is.EqualTo("[INFO]"));
            Assert.That(firstRow.Q<Label>("Category")?.text, Is.EqualTo("Player"));
            Assert.That(firstRow.Q<Label>("Message")?.text, Is.EqualTo("再生開始"));
            Assert.That(firstRow.Q<Label>("Exception")?.text, Is.EqualTo(string.Empty));
            Assert.That(firstRow.Q<Label>("Exception")?.ClassListContains("unitykits-log-viewer__hidden"), Is.True);

            var secondRow = body[1];
            Assert.That(secondRow.Q<Label>("Timestamp")?.text, Is.EqualTo("[12:34:57]"));
            Assert.That(secondRow.Q<Label>("Level")?.text, Is.EqualTo("[FAIL]"));
            Assert.That(secondRow.Q<Label>("Category")?.text, Is.EqualTo("Input"));
            Assert.That(secondRow.Q<Label>("Message")?.text, Is.EqualTo("入力失敗"));
            Assert.That(secondRow.Q<Label>("Exception")?.text, Does.Contain("InvalidOperationException"));
            Assert.That(secondRow.Q<Label>("Exception")?.ClassListContains("unitykits-log-viewer__hidden"), Is.False);
        }

        [Test]
        public void DynamicBufferAddAndClear_UpdatesPooledRowsInRealTime()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var root = _root!;
            using var tree = LogViewerVisualTree.BuildInto(root, model, static () => { });
            tree.SetVisible(true);

            var body = root.Q<VisualElement>(LogViewerVisualTree.BodyContainerName)!;
            Assert.That(body.childCount, Is.EqualTo(0));

            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "App.Core", "1件目"));
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Warning, "App.Core", "2件目"));

            Assert.That(body.childCount, Is.EqualTo(2));
            Assert.That(body[0].style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(body[1].style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(body[1].Q<Label>("Message")?.text, Is.EqualTo("2件目"));

            buffer.Clear();
            Assert.That(body[0].style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(body[1].style.display.value, Is.EqualTo(DisplayStyle.None));

            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Error, "App.Core", "再追加"));
            Assert.That(body.childCount, Is.EqualTo(2));
            Assert.That(body[0].style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(body[0].Q<Label>("Message")?.text, Is.EqualTo("再追加"));
            Assert.That(body[0].ClassListContains(LogViewerVisualTree.ErrorRowClassName), Is.True);
            Assert.That(body[0].ClassListContains(LogViewerVisualTree.InfoRowClassName), Is.False);
            Assert.That(body[1].style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void SetVisible_SkipsRefreshWhileHidden_AndSyncsOnShow()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var root = _root!;
            using var tree = LogViewerVisualTree.BuildInto(root, model, static () => { });
            tree.SetVisible(false);

            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "App.Core", "非表示中のログ"));

            var body = root.Q<VisualElement>(LogViewerVisualTree.BodyContainerName)!;
            Assert.That(body.childCount, Is.EqualTo(0));
            Assert.That(tree.DisplayedText, Is.Empty);

            tree.SetVisible(true);
            Assert.That(body.childCount, Is.EqualTo(1));
            Assert.That(body[0].Q<Label>("Message")?.text, Is.EqualTo("非表示中のログ"));
            Assert.That(tree.DisplayedText, Does.Contain("非表示中のログ"));
        }

        [Test]
        public void Dispose_DetachesHandlersAndIgnoresSubsequentChangesAndButtons()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "App.Core", "既存"));

            var closed = false;
            var root = _root!;
            var tree = LogViewerVisualTree.BuildInto(root, model, () => closed = true);
            tree.SetVisible(true);

            var clearButton = root.Q<Button>(LogViewerVisualTree.ClearButtonName)!;
            var closeButton = root.Q<Button>(LogViewerVisualTree.CloseButtonName)!;
            var panel = tree.Panel;

            tree.Dispose();

            Assert.That(panel.parent, Is.Null);

            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "App.Core", "破棄後"));
            SendSubmit(clearButton);
            SendSubmit(closeButton);

            Assert.That(buffer.Count, Is.EqualTo(2));
            Assert.That(closed, Is.False);
            Assert.That(tree.DisplayedText, Is.Empty);
        }

        [Test]
        public void WorkerThreadBufferAdd_DoesNotThrow_AndUpdatesOnFlushPendingRefresh()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var root = _root!;
            using var tree = LogViewerVisualTree.BuildInto(root, model, static () => { });
            tree.SetVisible(true);

            Task.Run(() =>
                    buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "App.Worker", "ワーカースレッドログ"))
                )
                .GetAwaiter()
                .GetResult();

            var body = root.Q<VisualElement>(LogViewerVisualTree.BodyContainerName)!;
            Assert.That(body.childCount, Is.EqualTo(0));

            tree.FlushPendingRefresh();

            Assert.That(body.childCount, Is.EqualTo(1));
            Assert.That(body[0].Q<Label>("Message")?.text, Is.EqualTo("ワーカースレッドログ"));
            Assert.That(tree.DisplayedText, Does.Contain("ワーカースレッドログ"));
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

            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "Example.Audio", "A"));
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "Example.Input", "B"));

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

            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Trace, "App.Core", "trace msg"));
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Debug, "App.Core", "debug msg"));
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "App.Core", "info msg"));
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Warning, "App.Core", "warn msg"));
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Error, "App.Core", "error msg"));
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Critical, "App.Core", "critical msg"));
            buffer.Add(
                new LogEntry(
                    FixedTimestamp,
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
        public void BuildInto_DisablesRichTextOnAllRowLabels()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(
                new LogEntry(
                    FixedTimestamp,
                    LogLevel.Error,
                    "App.<color=red>Core</color>",
                    "<b>bold</b> message",
                    new InvalidOperationException("<size=99>boom</size>")
                )
            );

            var root = _root!;
            using var tree = LogViewerVisualTree.BuildInto(root, model, static () => { });
            tree.SetVisible(true);

            var body = root.Q<VisualElement>(LogViewerVisualTree.BodyContainerName)!;
            Assert.That(body.childCount, Is.EqualTo(1));

            var row = body[0];
            var labelNames = new[] { "Timestamp", "Level", "Category", "Message", "Exception" };
            foreach (var labelName in labelNames)
            {
                var label = row.Q<Label>(labelName);
                Assert.That(label, Is.Not.Null, $"Label '{labelName}' was not found.");
                Assert.That(label!.enableRichText, Is.False, $"Label '{labelName}' must disable rich text.");
            }
        }

        [Test]
        public void RefreshAndDisplayedText_WithDefaultEntryAndThrowingExceptionToString_DoNotThrowAndFallbackToTypeName()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(default);
            buffer.Add(
                new LogEntry(FixedTimestamp, LogLevel.Error, "App.Core", "壊れた例外", new ThrowingToStringException())
            );

            var root = _root!;
            using var tree = LogViewerVisualTree.BuildInto(root, model, static () => { });
            Assert.DoesNotThrow(() => tree.SetVisible(true));
            Assert.DoesNotThrow(() => tree.Refresh());

            var displayed = string.Empty;
            Assert.DoesNotThrow(() => displayed = tree.DisplayedText);

            var expectedTypeName = typeof(ThrowingToStringException).FullName ?? typeof(ThrowingToStringException).Name;
            Assert.That(displayed, Does.Contain("壊れた例外"));
            Assert.That(displayed, Does.Contain(expectedTypeName));

            var body = root.Q<VisualElement>(LogViewerVisualTree.BodyContainerName)!;
            Assert.That(body.childCount, Is.EqualTo(2));
            Assert.That(body[1].Q<Label>("Exception")?.text, Is.EqualTo(expectedTypeName));
        }

        [Test]
        public void Clear_HidesExcessPooledRows_AndClearsMessageAndExceptionText()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(
                new LogEntry(
                    FixedTimestamp,
                    LogLevel.Error,
                    "App.Core",
                    "1件目メッセージ",
                    new InvalidOperationException("first-boom")
                )
            );
            buffer.Add(
                new LogEntry(
                    FixedTimestamp.AddSeconds(1),
                    LogLevel.Error,
                    "App.Core",
                    "2件目メッセージ",
                    new InvalidOperationException("second-boom")
                )
            );

            var root = _root!;
            using var tree = LogViewerVisualTree.BuildInto(root, model, static () => { });
            tree.SetVisible(true);

            var body = root.Q<VisualElement>(LogViewerVisualTree.BodyContainerName)!;
            Assert.That(body.childCount, Is.EqualTo(2));

            buffer.Clear();

            for (var i = 0; i < body.childCount; i++)
            {
                Assert.That(body[i].style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(body[i].Q<Label>("Message")?.text, Is.EqualTo(string.Empty));
                Assert.That(body[i].Q<Label>("Exception")?.text, Is.EqualTo(string.Empty));
            }
        }

        [Test]
        public void BuildInto_NullArguments_ThrowArgumentNullException()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);
            var root = _root!;

            Assert.Throws<ArgumentNullException>(() => LogViewerVisualTree.BuildInto(null!, model, static () => { }));
            Assert.Throws<ArgumentNullException>(() => LogViewerVisualTree.BuildInto(root, null!, static () => { }));
            Assert.Throws<ArgumentNullException>(() => LogViewerVisualTree.BuildInto(root, model, null!));
        }

        [Test]
        public void CycleCategory_WithNoCategoriesOrAfterClear_ResetsToEmpty()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            var root = _root!;
            using var tree = LogViewerVisualTree.BuildInto(root, model, static () => { });
            tree.SetVisible(true);

            var categoryButton = root.Q<Button>(LogViewerVisualTree.CategoryButtonName)!;

            // カテゴリ 0 件で押下しても例外を出さず空文字を維持する
            SendSubmit(categoryButton);
            Assert.That(model.CategoryFilter, Is.EqualTo(string.Empty));

            // カテゴリ選択後にバッファをクリアして再押下すると空文字へ戻る
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "Example.Audio", "A"));
            SendSubmit(categoryButton);
            Assert.That(model.CategoryFilter, Is.EqualTo("Example.Audio"));

            buffer.Clear();
            SendSubmit(categoryButton);
            Assert.That(model.CategoryFilter, Is.EqualTo(string.Empty));
        }

        private static void SendSubmit(Button button)
        {
            using var evt = NavigationSubmitEvent.GetPooled();
            evt.target = button;
            button.SendEvent(evt);
        }

        private sealed class ThrowingToStringException : Exception
        {
            public override string ToString() => throw new InvalidOperationException("ToString failed");
        }
    }
}
