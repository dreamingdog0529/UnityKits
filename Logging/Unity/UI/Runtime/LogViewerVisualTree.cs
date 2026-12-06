using System;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using R3;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Logging.UI
{
    internal sealed class LogViewerVisualTree : IDisposable
    {
        internal const string PanelName = "Panel";
        internal const string HeaderName = "Header";
        internal const string LevelButtonName = "Button_レベル";
        internal const string CategoryButtonName = "Button_カテゴリ";
        internal const string ClearButtonName = "Button_クリア";
        internal const string CloseButtonName = "Button_閉じる";
        internal const string ScrollViewName = "Scroll";
        internal const string BodyLabelName = "Body";

        // LogLevel.None は共有の LogLevelFilter 経由でファイル出力を含む全ログを止めてしまうため循環対象に含めない
        private static readonly LogLevel[] _levelCycle = { LogLevel.Trace, LogLevel.Debug, LogLevel.Information, LogLevel.Warning, LogLevel.Error, LogLevel.Critical };

        private static readonly Color _panelBackgroundColor = new(0.08f, 0.08f, 0.1f, 0.97f);
        private static readonly Color _buttonBackgroundColor = new(0.22f, 0.22f, 0.26f, 1f);
        private static readonly Color _viewportBackgroundColor = new(0f, 0f, 0f, 0.35f);

        private readonly LogViewerModel _model;
        private readonly StringBuilder _refreshBuilder = new();
        private readonly VisualElement _panel;
        private readonly Button _levelButton;
        private readonly Button _categoryButton;
        private readonly ScrollView _scrollView;
        private readonly Label _bodyLabel;
        private DisposableBag _disposables;
        private bool _disposed;

        private LogViewerVisualTree(LogViewerModel model, VisualElement panel, Button levelButton, Button categoryButton, ScrollView scrollView, Label bodyLabel)
        {
            _model = model;
            _panel = panel;
            _levelButton = levelButton;
            _categoryButton = categoryButton;
            _scrollView = scrollView;
            _bodyLabel = bodyLabel;

            _model.Changed.Subscribe(_ => Refresh()).AddTo(ref _disposables);
        }

        public bool IsVisible => _panel.style.display != DisplayStyle.None;

        public string DisplayedText => _bodyLabel.text ?? string.Empty;

        public VisualElement Panel => _panel;

        public static LogViewerVisualTree BuildInto(VisualElement container, LogViewerModel model, Action onClose, FontDefinition? fontDefinition = null)
        {
            if (container is null)
                throw new ArgumentNullException(nameof(container));
            if (model is null)
                throw new ArgumentNullException(nameof(model));
            if (onClose is null)
                throw new ArgumentNullException(nameof(onClose));

            container.style.flexGrow = 1f;
            container.style.width = Length.Percent(100f);
            container.style.height = Length.Percent(100f);
            if (fontDefinition is { } font)
                container.style.unityFontDefinition = font;

            var panel = new VisualElement { name = PanelName };
            panel.AddToClassList("unitykits-log-viewer");
            panel.style.position = Position.Absolute;
            panel.style.left = Length.Percent(2f);
            panel.style.right = Length.Percent(2f);
            panel.style.top = Length.Percent(3f);
            panel.style.bottom = Length.Percent(3f);
            panel.style.paddingLeft = 20f;
            panel.style.paddingRight = 20f;
            panel.style.paddingTop = 16f;
            panel.style.paddingBottom = 16f;
            panel.style.flexDirection = FlexDirection.Column;
            panel.style.backgroundColor = _panelBackgroundColor;
            container.Add(panel);

            var header = new VisualElement { name = HeaderName };
            header.AddToClassList("unitykits-log-viewer__header");
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.marginBottom = 12f;
            panel.Add(header);

            var title = new Label("ログビューア") { name = "Title" };
            title.AddToClassList("unitykits-log-viewer__title");
            title.style.fontSize = 26f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = Color.white;
            title.style.unityTextAlign = TextAnchor.MiddleLeft;
            title.style.marginRight = 12f;
            header.Add(title);

            LogViewerVisualTree? tree = null;
            var levelButton = CreateHeaderButton(LevelButtonName, "レベル", () => tree?.CycleLevel());
            var categoryButton = CreateHeaderButton(CategoryButtonName, "カテゴリ", () => tree?.CycleCategory());
            var clearButton = CreateHeaderButton(ClearButtonName, "クリア", () => model.Clear());
            var closeButton = CreateHeaderButton(CloseButtonName, "閉じる", onClose);
            closeButton.style.marginRight = 0f;

            header.Add(levelButton);
            header.Add(categoryButton);
            header.Add(clearButton);
            header.Add(closeButton);

            var scrollView = new ScrollView(ScrollViewMode.Vertical) { name = ScrollViewName };
            scrollView.AddToClassList("unitykits-log-viewer__scroll");
            scrollView.style.flexGrow = 1f;
            scrollView.style.flexShrink = 1f;
            scrollView.style.backgroundColor = _viewportBackgroundColor;
            scrollView.style.paddingLeft = 10f;
            scrollView.style.paddingRight = 10f;
            scrollView.style.paddingTop = 8f;
            scrollView.style.paddingBottom = 8f;
            panel.Add(scrollView);

            var bodyLabel = new Label(string.Empty) { name = BodyLabelName };
            bodyLabel.AddToClassList("unitykits-log-viewer__body");
            bodyLabel.style.fontSize = 20f;
            bodyLabel.style.color = Color.white;
            bodyLabel.style.whiteSpace = WhiteSpace.Normal;
            bodyLabel.style.unityTextAlign = TextAnchor.UpperLeft;
            bodyLabel.pickingMode = PickingMode.Ignore;
            scrollView.Add(bodyLabel);

            tree = new LogViewerVisualTree(model, panel, levelButton, categoryButton, scrollView, bodyLabel);
            return tree;
        }

        public void SetVisible(bool visible)
        {
            if (_disposed)
                return;

            _panel.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (visible)
                Refresh();
        }

        public void Refresh()
        {
            if (_disposed || !IsVisible)
                return;

            _levelButton.text = string.Format(CultureInfo.InvariantCulture, "レベル: {0}", _model.MinimumLevel);
            var category = _model.CategoryFilter;
            _categoryButton.text = category.Length == 0 ? "カテゴリ: すべて" : string.Format(CultureInfo.InvariantCulture, "カテゴリ: {0}", ShortenCategory(category));

            var builder = _refreshBuilder;
            builder.Clear();
            foreach (var entry in _model.GetVisibleEntries())
            {
                builder.AppendFormat(CultureInfo.InvariantCulture, "[{0:HH:mm:ss}] [{1}] {2}: {3}\n", entry.Timestamp.ToLocalTime(), entry.Level, ShortenCategory(entry.Category), entry.Message);
                if (entry.Exception != null)
                {
                    builder.Append(entry.Exception.ToString());
                    builder.Append('\n');
                }
            }

            _bodyLabel.text = builder.ToString();
            ScrollToBottom();
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _disposables.Dispose();
        }

        private void CycleLevel()
        {
            if (_disposed)
                return;

            var current = Array.IndexOf(_levelCycle, _model.MinimumLevel);
            _model.MinimumLevel = _levelCycle[(current + 1) % _levelCycle.Length];
        }

        private void CycleCategory()
        {
            if (_disposed)
                return;

            var categories = _model.GetCategories();
            var current = _model.CategoryFilter;
            var index = -1;
            for (var i = 0; i < categories.Count; i++)
            {
                if (categories[i] == current)
                    index = i;
            }

            _model.CategoryFilter = index + 1 >= categories.Count ? string.Empty : categories[index + 1];
        }

        private void ScrollToBottom()
        {
            _scrollView.verticalScroller.value = _scrollView.verticalScroller.highValue;
            _scrollView.schedule.Execute(() =>
            {
                if (!_disposed)
                    _scrollView.verticalScroller.value = _scrollView.verticalScroller.highValue;
            });
        }

        private static Button CreateHeaderButton(string name, string text, Action onClick)
        {
            var button = new Button(onClick) { name = name, text = text };
            button.AddToClassList("unitykits-log-viewer__button");
            button.style.flexGrow = 1f;
            button.style.height = 44f;
            button.style.fontSize = 22f;
            button.style.color = Color.white;
            button.style.backgroundColor = _buttonBackgroundColor;
            button.style.borderTopWidth = 0f;
            button.style.borderBottomWidth = 0f;
            button.style.borderLeftWidth = 0f;
            button.style.borderRightWidth = 0f;
            button.style.marginRight = 12f;
            button.style.unityTextAlign = TextAnchor.MiddleCenter;
            return button;
        }

        private static string ShortenCategory(string category)
        {
            var index = category.LastIndexOf('.');
            return index >= 0 && index + 1 < category.Length ? category.Substring(index + 1) : category;
        }
    }
}
