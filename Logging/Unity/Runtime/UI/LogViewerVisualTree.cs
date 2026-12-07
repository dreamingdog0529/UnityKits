using System;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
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
        internal const string BodyContainerName = "Body";

        internal const string WarningRowClassName = "unitykits-log-viewer__row--warning";
        internal const string ErrorRowClassName = "unitykits-log-viewer__row--error";
        internal const string CriticalRowClassName = "unitykits-log-viewer__row--critical";
        internal const string InfoRowClassName = "unitykits-log-viewer__row--info";
        internal const string DebugRowClassName = "unitykits-log-viewer__row--debug";
        internal const string TraceRowClassName = "unitykits-log-viewer__row--trace";

        private const string ResourceRoot = "UnityKits/Logging/";
        private const string StyleSheetPath = ResourceRoot + "LogViewer";
        private const string PanelTemplatePath = ResourceRoot + "LogViewer";
        private const string EntryRowTemplatePath = ResourceRoot + "LogViewerEntryRow";
        private const string CompactClassName = "unitykits-log-viewer--compact";
        private const string HiddenClassName = "unitykits-log-viewer__hidden";
        private const float CompactWidthThreshold = 1200f;

        // LogLevel.None は共有の LogLevelFilter 経由でファイル出力を含む全ログを止めてしまうため循環対象に含めない
        private static readonly LogLevel[] _levelCycle =
        {
            LogLevel.Trace,
            LogLevel.Debug,
            LogLevel.Information,
            LogLevel.Warning,
            LogLevel.Error,
            LogLevel.Critical,
        };

        private readonly LogViewerModel _model;
        private readonly StringBuilder _refreshBuilder = new();
        private readonly VisualTreeAsset _entryRowTemplate;
        private readonly VisualElement _panel;
        private readonly Button _levelButton;
        private readonly Button _categoryButton;
        private readonly ScrollView _scrollView;
        private readonly VisualElement _bodyContainer;
        private bool _disposed;

        private LogViewerVisualTree(
            LogViewerModel model,
            VisualTreeAsset entryRowTemplate,
            VisualElement panel,
            Button levelButton,
            Button categoryButton,
            ScrollView scrollView,
            VisualElement bodyContainer
        )
        {
            _model = model;
            _entryRowTemplate = entryRowTemplate;
            _panel = panel;
            _levelButton = levelButton;
            _categoryButton = categoryButton;
            _scrollView = scrollView;
            _bodyContainer = bodyContainer;

            _panel.RegisterCallback<GeometryChangedEvent>(OnPanelGeometryChanged);
            _model.Changed += Refresh;
        }

        public bool IsVisible => _panel.style.display != DisplayStyle.None;

        public string DisplayedText => _refreshBuilder.ToString();

        public VisualElement Panel => _panel;

        public static LogViewerVisualTree BuildInto(
            VisualElement container,
            LogViewerModel model,
            Action onClose,
            FontDefinition? fontDefinition = null
        )
        {
            if (container is null)
            {
                throw new ArgumentNullException(nameof(container));
            }

            if (model is null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            if (onClose is null)
            {
                throw new ArgumentNullException(nameof(onClose));
            }

            var defaultStyleSheet = LoadRequired<StyleSheet>(StyleSheetPath);
            var panelTemplate = LoadRequired<VisualTreeAsset>(PanelTemplatePath);
            var entryRowTemplate = LoadRequired<VisualTreeAsset>(EntryRowTemplatePath);

            container.style.flexGrow = 1f;
            container.style.width = Length.Percent(100f);
            container.style.height = Length.Percent(100f);
            if (!container.styleSheets.Contains(defaultStyleSheet))
            {
                container.styleSheets.Insert(0, defaultStyleSheet);
            }

            if (fontDefinition is { } font)
            {
                container.style.unityFontDefinition = font;
            }

            var panel = CloneInto(panelTemplate, container);
            var levelButton = panel.Q<Button>(LevelButtonName)
                ?? throw new InvalidOperationException(
                    $"Missing required Button '{LevelButtonName}' in LogViewer UXML."
                );
            var categoryButton = panel.Q<Button>(CategoryButtonName)
                ?? throw new InvalidOperationException(
                    $"Missing required Button '{CategoryButtonName}' in LogViewer UXML."
                );
            var clearButton = panel.Q<Button>(ClearButtonName)
                ?? throw new InvalidOperationException(
                    $"Missing required Button '{ClearButtonName}' in LogViewer UXML."
                );
            var closeButton = panel.Q<Button>(CloseButtonName)
                ?? throw new InvalidOperationException(
                    $"Missing required Button '{CloseButtonName}' in LogViewer UXML."
                );
            var scrollView = panel.Q<ScrollView>(ScrollViewName)
                ?? throw new InvalidOperationException(
                    $"Missing required ScrollView '{ScrollViewName}' in LogViewer UXML."
                );
            var bodyContainer = panel.Q<VisualElement>(BodyContainerName)
                ?? throw new InvalidOperationException(
                    $"Missing required VisualElement '{BodyContainerName}' in LogViewer UXML."
                );

            LogViewerVisualTree? tree = null;
            levelButton.clicked += () => tree?.CycleLevel();
            categoryButton.clicked += () => tree?.CycleCategory();
            clearButton.clicked += () => model.Clear();
            closeButton.clicked += onClose;

            tree = new LogViewerVisualTree(
                model,
                entryRowTemplate,
                panel,
                levelButton,
                categoryButton,
                scrollView,
                bodyContainer
            );
            return tree;
        }

        public static string FormatLevelTag(LogLevel level)
        {
            return level switch
            {
                LogLevel.Trace => "[TRCE]",
                LogLevel.Debug => "[DBUG]",
                LogLevel.Information => "[INFO]",
                LogLevel.Warning => "[WARN]",
                LogLevel.Error => "[FAIL]",
                LogLevel.Critical => "[CRIT]",
                _ => "[NONE]",
            };
        }

        public void SetVisible(bool visible)
        {
            if (_disposed)
            {
                return;
            }

            _panel.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (visible)
            {
                Refresh();
            }
        }

        public void Refresh()
        {
            if (_disposed || !IsVisible)
            {
                return;
            }

            _levelButton.text = string.Format(
                CultureInfo.InvariantCulture,
                "レベル: {0}",
                FormatLevelTag(_model.MinimumLevel)
            );
            var category = _model.CategoryFilter;
            _categoryButton.text =
                category.Length == 0
                    ? "カテゴリ: すべて"
                    : string.Format(CultureInfo.InvariantCulture, "カテゴリ: {0}", ShortenCategory(category));

            var builder = _refreshBuilder;
            builder.Clear();
            _bodyContainer.Clear();

            foreach (var entry in _model.GetVisibleEntries())
            {
                var levelTag = FormatLevelTag(entry.Level);
                var shortCategory = ShortenCategory(entry.Category);
                var timestampText = string.Format(
                    CultureInfo.InvariantCulture,
                    "[{0:HH:mm:ss}]",
                    entry.Timestamp.ToLocalTime()
                );

                builder.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0} {1} {2}: {3}\n",
                    timestampText,
                    levelTag,
                    shortCategory,
                    entry.Message
                );
                if (entry.Exception is not null)
                {
                    builder.Append(entry.Exception.ToString());
                    builder.Append('\n');
                }

                BuildEntryRow(entry, timestampText, levelTag, shortCategory);
            }

            ScrollToBottom();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _panel.UnregisterCallback<GeometryChangedEvent>(OnPanelGeometryChanged);
            _model.Changed -= Refresh;
        }

        private void BuildEntryRow(in LogEntry entry, string timestampText, string levelTag, string shortCategory)
        {
            var row = CloneInto(_entryRowTemplate, _bodyContainer);
            ApplySeverityClasses(row, entry.Level, entry.Exception is not null);

            var timestampLabel = row.Q<Label>("Timestamp")
                ?? throw new InvalidOperationException("Missing required Label 'Timestamp' in LogViewerEntryRow UXML.");
            var levelLabel = row.Q<Label>("Level")
                ?? throw new InvalidOperationException("Missing required Label 'Level' in LogViewerEntryRow UXML.");
            var categoryLabel = row.Q<Label>("Category")
                ?? throw new InvalidOperationException("Missing required Label 'Category' in LogViewerEntryRow UXML.");
            var messageLabel = row.Q<Label>("Message")
                ?? throw new InvalidOperationException("Missing required Label 'Message' in LogViewerEntryRow UXML.");
            var exceptionLabel = row.Q<Label>("Exception")
                ?? throw new InvalidOperationException("Missing required Label 'Exception' in LogViewerEntryRow UXML.");

            timestampLabel.text = timestampText;
            levelLabel.text = levelTag;
            categoryLabel.text = shortCategory;
            messageLabel.text = entry.Message;

            if (entry.Exception is not null)
            {
                exceptionLabel.text = entry.Exception.ToString();
                exceptionLabel.RemoveFromClassList(HiddenClassName);
            }
            else
            {
                exceptionLabel.text = string.Empty;
                exceptionLabel.AddToClassList(HiddenClassName);
            }
        }

        private static void ApplySeverityClasses(VisualElement row, LogLevel level, bool hasException)
        {
            if (level == LogLevel.Critical)
            {
                row.AddToClassList(ErrorRowClassName);
                row.AddToClassList(CriticalRowClassName);
                return;
            }

            if (level == LogLevel.Error || hasException)
            {
                row.AddToClassList(ErrorRowClassName);
                return;
            }

            switch (level)
            {
                case LogLevel.Warning:
                    row.AddToClassList(WarningRowClassName);
                    break;
                case LogLevel.Information:
                    row.AddToClassList(InfoRowClassName);
                    break;
                case LogLevel.Debug:
                    row.AddToClassList(DebugRowClassName);
                    break;
                case LogLevel.Trace:
                    row.AddToClassList(TraceRowClassName);
                    break;
            }
        }

        private void OnPanelGeometryChanged(GeometryChangedEvent evt)
        {
            if (_disposed)
            {
                return;
            }

            var isCompact = evt.newRect.width < CompactWidthThreshold || evt.newRect.width < evt.newRect.height;
            _panel.EnableInClassList(CompactClassName, isCompact);
        }

        private void CycleLevel()
        {
            if (_disposed)
            {
                return;
            }

            var current = Array.IndexOf(_levelCycle, _model.MinimumLevel);
            _model.MinimumLevel = _levelCycle[(current + 1) % _levelCycle.Length];
        }

        private void CycleCategory()
        {
            if (_disposed)
            {
                return;
            }

            var categories = _model.GetCategories();
            var current = _model.CategoryFilter;
            var index = -1;
            for (var i = 0; i < categories.Count; i++)
            {
                if (categories[i] == current)
                {
                    index = i;
                }
            }

            _model.CategoryFilter = index + 1 >= categories.Count ? string.Empty : categories[index + 1];
        }

        private void ScrollToBottom()
        {
            _scrollView.verticalScroller.value = _scrollView.verticalScroller.highValue;
            _scrollView.schedule.Execute(() =>
            {
                if (!_disposed)
                {
                    _scrollView.verticalScroller.value = _scrollView.verticalScroller.highValue;
                }
            });
        }

        private static VisualElement CloneInto(VisualTreeAsset template, VisualElement parent)
        {
            var container = template.Instantiate();
            if (container.childCount == 0)
            {
                throw new InvalidOperationException(
                    $"UXML template '{template.name}' did not produce any root element."
                );
            }

            var root = container[0];
            parent.Add(root);
            return root;
        }

        private static T LoadRequired<T>(string resourcePath)
            where T : UnityEngine.Object
        {
            var asset = Resources.Load<T>(resourcePath);
            if (asset == null)
            {
                throw new InvalidOperationException(
                    $"Required Logging.UI asset could not be loaded from Resources: '{resourcePath}' ({typeof(T).Name})."
                );
            }

            return asset;
        }

        private static string ShortenCategory(string category)
        {
            var index = category.LastIndexOf('.');
            return index >= 0 && index + 1 < category.Length ? category.Substring(index + 1) : category;
        }
    }
}
