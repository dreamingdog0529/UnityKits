using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Logging.UI
{
    /// <summary>
    /// ログビューアの UI Toolkit ビジュアルツリー構築・更新・破棄を担当します。
    /// </summary>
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

        private static readonly string[] _levelButtonLabels =
        {
            "レベル: [TRCE]",
            "レベル: [DBUG]",
            "レベル: [INFO]",
            "レベル: [WARN]",
            "レベル: [FAIL]",
            "レベル: [CRIT]",
            "レベル: [NONE]",
        };

        private readonly LogViewerModel _model;
        private readonly VisualTreeAsset _entryRowTemplate;
        private readonly VisualElement _panel;
        private readonly Button _levelButton;
        private readonly Button _categoryButton;
        private readonly Button _clearButton;
        private readonly Button _closeButton;
        private readonly ScrollView _scrollView;
        private readonly VisualElement _bodyContainer;
        private readonly SynchronizationContext? _syncContext;
        private readonly int _ownerThreadId;
        private readonly List<EntryRow> _rowPool = new();
        private readonly List<LogEntry> _visibleEntriesScratch = new();
        private readonly Action _onLevelClicked;
        private readonly Action _onCategoryClicked;
        private readonly Action _onClearClicked;
        private readonly Action _onCloseClicked;
        private readonly Action _onScrollToBottom;
        private IVisualElementScheduledItem? _scrollScheduledItem;
        private volatile bool _isVisible;
        private int _dirty;
        private int _disposed;

        private LogViewerVisualTree(
            LogViewerModel model,
            VisualTreeAsset entryRowTemplate,
            VisualElement panel,
            Button levelButton,
            Button categoryButton,
            Button clearButton,
            Button closeButton,
            ScrollView scrollView,
            VisualElement bodyContainer,
            Action onClose
        )
        {
            _model = model;
            _entryRowTemplate = entryRowTemplate;
            _panel = panel;
            _levelButton = levelButton;
            _categoryButton = categoryButton;
            _clearButton = clearButton;
            _closeButton = closeButton;
            _scrollView = scrollView;
            _bodyContainer = bodyContainer;

            _syncContext = SynchronizationContext.Current;
            _ownerThreadId = Thread.CurrentThread.ManagedThreadId;
            _isVisible = _panel.style.display != DisplayStyle.None;

            _onLevelClicked = CycleLevel;
            _onCategoryClicked = CycleCategory;
            _onClearClicked = _model.Clear;
            _onCloseClicked = onClose;
            _onScrollToBottom = ApplyScrollToBottom;

            _levelButton.clicked += _onLevelClicked;
            _categoryButton.clicked += _onCategoryClicked;
            _clearButton.clicked += _onClearClicked;
            _closeButton.clicked += _onCloseClicked;

            _panel.RegisterCallback<GeometryChangedEvent>(OnPanelGeometryChanged);
            _model.Changed += OnModelChanged;
        }

        /// <summary>
        /// パネルが現在表示中かどうかを取得します。
        /// </summary>
        public bool IsVisible => _panel.style.display != DisplayStyle.None;

        /// <summary>
        /// 現在表示中のログエントリを整形したテキストを取得します。
        /// </summary>
        public string DisplayedText
        {
            get
            {
                if (IsDisposed || !IsVisible)
                {
                    return string.Empty;
                }

                _model.FillVisibleEntries(_visibleEntriesScratch);
                try
                {
                    if (_visibleEntriesScratch.Count == 0)
                    {
                        return string.Empty;
                    }

                    var builder = new StringBuilder(_visibleEntriesScratch.Count * 96);
                    for (var i = 0; i < _visibleEntriesScratch.Count; i++)
                    {
                        var entry = _visibleEntriesScratch[i];
                        var levelTag = FormatLevelTag(entry.Level);
                        var shortCategory = ShortenCategory(entry.Category);
                        builder.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "[{0:HH:mm:ss}] {1} {2}: {3}\n",
                            entry.Timestamp,
                            levelTag,
                            shortCategory,
                            entry.Message
                        );

                        if (entry.Exception is not null)
                        {
                            builder.Append(SafeFormatException(entry.Exception));
                            builder.Append('\n');
                        }
                    }

                    return builder.ToString();
                }
                finally
                {
                    _visibleEntriesScratch.Clear();
                }
            }
        }

        /// <summary>
        /// ルートパネルの <see cref="VisualElement"/> を取得します。
        /// </summary>
        public VisualElement Panel => _panel;

        private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        /// <summary>
        /// 指定したコンテナ配下にログビューアのビジュアルツリーを構築します。
        /// </summary>
        /// <param name="container">配置先の <see cref="VisualElement"/>。</param>
        /// <param name="model">表示データを供給する <see cref="LogViewerModel"/>。</param>
        /// <param name="onClose">閉じるボタン押下時に呼び出されるコールバック。</param>
        /// <param name="fontDefinition">適用する任意の <see cref="FontDefinition"/>。</param>
        /// <returns>構築された <see cref="LogViewerVisualTree"/>。</returns>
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

            var panel = InstantiateRoot(panelTemplate);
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

            var previousFlexGrow = container.style.flexGrow;
            var previousWidth = container.style.width;
            var previousHeight = container.style.height;
            var previousFontDefinition = container.style.unityFontDefinition;
            var addedStyleSheet = false;
            var modifiedFontDefinition = false;

            try
            {
                container.style.flexGrow = 1f;
                container.style.width = Length.Percent(100f);
                container.style.height = Length.Percent(100f);
                if (!container.styleSheets.Contains(defaultStyleSheet))
                {
                    container.styleSheets.Insert(0, defaultStyleSheet);
                    addedStyleSheet = true;
                }

                if (fontDefinition is { } font)
                {
                    container.style.unityFontDefinition = font;
                    modifiedFontDefinition = true;
                }

                container.Add(panel);

                return new LogViewerVisualTree(
                    model,
                    entryRowTemplate,
                    panel,
                    levelButton,
                    categoryButton,
                    clearButton,
                    closeButton,
                    scrollView,
                    bodyContainer,
                    onClose
                );
            }
            catch
            {
                panel.RemoveFromHierarchy();
                if (addedStyleSheet)
                {
                    container.styleSheets.Remove(defaultStyleSheet);
                }

                container.style.flexGrow = previousFlexGrow;
                container.style.width = previousWidth;
                container.style.height = previousHeight;
                if (modifiedFontDefinition)
                {
                    container.style.unityFontDefinition = previousFontDefinition;
                }

                throw;
            }
        }

        /// <summary>
        /// <see cref="LogLevel"/> を 4 文字の固定幅タグへ整形します。
        /// </summary>
        /// <param name="level">整形対象のログレベル。</param>
        /// <returns>角括弧で囲まれた固定長レベルタグ。</returns>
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

        /// <summary>
        /// パネルの表示状態を切り替えます。表示状態にした場合は内容を最新化します。
        /// </summary>
        /// <param name="visible">表示する場合は <see langword="true"/>、非表示にする場合は <see langword="false"/>。</param>
        public void SetVisible(bool visible)
        {
            if (IsDisposed)
            {
                return;
            }

            _isVisible = visible;
            _panel.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (visible)
            {
                Refresh();
            }
        }

        /// <summary>
        /// モデルの現在状態に基づいてヘッダボタンとログ行の表示を最新化します。
        /// </summary>
        public void Refresh()
        {
            if (IsDisposed || !IsVisible)
            {
                return;
            }

            Interlocked.Exchange(ref _dirty, 0);

            _levelButton.text = GetLevelButtonLabel(_model.MinimumLevel);
            var category = _model.CategoryFilter;
            _categoryButton.text =
                category.Length == 0
                    ? "カテゴリ: すべて"
                    : string.Format(CultureInfo.InvariantCulture, "カテゴリ: {0}", ShortenCategory(category));

            _model.FillVisibleEntries(_visibleEntriesScratch);
            try
            {
                var visibleCount = _visibleEntriesScratch.Count;
                for (var i = 0; i < visibleCount; i++)
                {
                    var row = GetOrCreateRow(i);
                    BindEntryRow(row, _visibleEntriesScratch[i]);
                }

                for (var i = visibleCount; i < _rowPool.Count; i++)
                {
                    var row = _rowPool[i];
                    row.Root.style.display = DisplayStyle.None;
                    row.TimestampLabel.text = string.Empty;
                    row.LevelLabel.text = string.Empty;
                    row.CategoryLabel.text = string.Empty;
                    row.MessageLabel.text = string.Empty;
                    row.ExceptionLabel.text = string.Empty;
                    row.ExceptionLabel.AddToClassList(HiddenClassName);
                }
            }
            finally
            {
                _visibleEntriesScratch.Clear();
            }

            ScrollToBottom();
        }

        internal void FlushPendingRefresh()
        {
            if (IsDisposed || Thread.CurrentThread.ManagedThreadId != _ownerThreadId)
            {
                return;
            }

            if (Interlocked.Exchange(ref _dirty, 0) != 0)
            {
                Refresh();
            }
        }

        /// <summary>
        /// イベント購読・スケジュール済み処理・階層内のパネル要素を解放します。
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _isVisible = false;
            _scrollScheduledItem?.Pause();
            _scrollScheduledItem = null;

            _levelButton.clicked -= _onLevelClicked;
            _categoryButton.clicked -= _onCategoryClicked;
            _clearButton.clicked -= _onClearClicked;
            _closeButton.clicked -= _onCloseClicked;

            _panel.UnregisterCallback<GeometryChangedEvent>(OnPanelGeometryChanged);
            _model.Changed -= OnModelChanged;
            _panel.RemoveFromHierarchy();
            _rowPool.Clear();
            _visibleEntriesScratch.Clear();
            _visibleEntriesScratch.TrimExcess();
        }

        private void OnModelChanged()
        {
            if (IsDisposed || !_isVisible)
            {
                return;
            }

            if (Thread.CurrentThread.ManagedThreadId == _ownerThreadId)
            {
                Interlocked.Exchange(ref _dirty, 0);
                Refresh();
                return;
            }

            if (Interlocked.Exchange(ref _dirty, 1) == 0)
            {
                _syncContext?.Post(static state => ((LogViewerVisualTree)state!).FlushPendingRefresh(), this);
            }
        }

        private EntryRow GetOrCreateRow(int index)
        {
            if (index < _rowPool.Count)
            {
                var existing = _rowPool[index];
                existing.Root.style.display = DisplayStyle.Flex;
                return existing;
            }

            var root = InstantiateRoot(_entryRowTemplate);
            var timestampLabel = root.Q<Label>("Timestamp")
                ?? throw new InvalidOperationException("Missing required Label 'Timestamp' in LogViewerEntryRow UXML.");
            var levelLabel = root.Q<Label>("Level")
                ?? throw new InvalidOperationException("Missing required Label 'Level' in LogViewerEntryRow UXML.");
            var categoryLabel = root.Q<Label>("Category")
                ?? throw new InvalidOperationException("Missing required Label 'Category' in LogViewerEntryRow UXML.");
            var messageLabel = root.Q<Label>("Message")
                ?? throw new InvalidOperationException("Missing required Label 'Message' in LogViewerEntryRow UXML.");
            var exceptionLabel = root.Q<Label>("Exception")
                ?? throw new InvalidOperationException("Missing required Label 'Exception' in LogViewerEntryRow UXML.");

            timestampLabel.enableRichText = false;
            levelLabel.enableRichText = false;
            categoryLabel.enableRichText = false;
            messageLabel.enableRichText = false;
            exceptionLabel.enableRichText = false;

            _bodyContainer.Add(root);

            var created = new EntryRow(root, timestampLabel, levelLabel, categoryLabel, messageLabel, exceptionLabel);
            _rowPool.Add(created);
            return created;
        }

        private static void BindEntryRow(EntryRow row, in LogEntry entry)
        {
            var exceptionText = entry.Exception is not null ? SafeFormatException(entry.Exception) : null;
            var hasException = exceptionText is not null;
            ApplySeverityClasses(row.Root, entry.Level, hasException);

            row.TimestampLabel.text = string.Format(CultureInfo.InvariantCulture, "[{0:HH:mm:ss}]", entry.Timestamp);
            row.LevelLabel.text = FormatLevelTag(entry.Level);
            row.CategoryLabel.text = ShortenCategory(entry.Category);
            row.MessageLabel.text = entry.Message;

            if (exceptionText is not null)
            {
                row.ExceptionLabel.text = exceptionText;
                row.ExceptionLabel.RemoveFromClassList(HiddenClassName);
            }
            else
            {
                row.ExceptionLabel.text = string.Empty;
                row.ExceptionLabel.AddToClassList(HiddenClassName);
            }
        }

        private static void ApplySeverityClasses(VisualElement row, LogLevel level, bool hasException)
        {
            var isCritical = level == LogLevel.Critical;
            var isError = isCritical || level == LogLevel.Error || hasException;

            row.EnableInClassList(CriticalRowClassName, isCritical);
            row.EnableInClassList(ErrorRowClassName, isError);
            row.EnableInClassList(WarningRowClassName, !isError && level == LogLevel.Warning);
            row.EnableInClassList(InfoRowClassName, !isError && level == LogLevel.Information);
            row.EnableInClassList(DebugRowClassName, !isError && level == LogLevel.Debug);
            row.EnableInClassList(TraceRowClassName, !isError && level == LogLevel.Trace);
        }

        private static string GetLevelButtonLabel(LogLevel level)
        {
            var index = (int)level;
            return (uint)index < (uint)_levelButtonLabels.Length
                ? _levelButtonLabels[index]
                : _levelButtonLabels[(int)LogLevel.None];
        }

        private void OnPanelGeometryChanged(GeometryChangedEvent evt)
        {
            if (IsDisposed)
            {
                return;
            }

            var isCompact = evt.newRect.width < CompactWidthThreshold || evt.newRect.width < evt.newRect.height;
            _panel.EnableInClassList(CompactClassName, isCompact);
        }

        private void CycleLevel()
        {
            if (IsDisposed)
            {
                return;
            }

            var current = Array.IndexOf(_levelCycle, _model.MinimumLevel);
            _model.MinimumLevel = _levelCycle[(current + 1) % _levelCycle.Length];
        }

        private void CycleCategory()
        {
            if (IsDisposed)
            {
                return;
            }

            var categories = _model.GetCategories();
            var current = _model.CategoryFilter;
            var index = -1;
            for (var i = 0; i < categories.Count; i++)
            {
                if (string.Equals(categories[i], current, StringComparison.Ordinal))
                {
                    index = i;
                    break;
                }
            }

            _model.CategoryFilter = index + 1 >= categories.Count ? string.Empty : categories[index + 1];
        }

        private void ScrollToBottom()
        {
            _scrollView.verticalScroller.value = _scrollView.verticalScroller.highValue;
            _scrollScheduledItem?.Pause();
            _scrollScheduledItem = _scrollView.schedule.Execute(_onScrollToBottom);
        }

        private void ApplyScrollToBottom()
        {
            if (!IsDisposed)
            {
                _scrollView.verticalScroller.value = _scrollView.verticalScroller.highValue;
            }
        }

        private static VisualElement InstantiateRoot(VisualTreeAsset template)
        {
            var container = template.Instantiate();
            if (container.childCount == 0)
            {
                throw new InvalidOperationException(
                    $"UXML template '{template.name}' did not produce any root element."
                );
            }

            return container[0];
        }

        private static string SafeFormatException(Exception exception)
        {
            try
            {
                return exception.ToString();
            }
            catch (Exception)
            {
                return exception.GetType().FullName ?? exception.GetType().Name;
            }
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

        private sealed class EntryRow
        {
            public EntryRow(
                VisualElement root,
                Label timestampLabel,
                Label levelLabel,
                Label categoryLabel,
                Label messageLabel,
                Label exceptionLabel
            )
            {
                Root = root;
                TimestampLabel = timestampLabel;
                LevelLabel = levelLabel;
                CategoryLabel = categoryLabel;
                MessageLabel = messageLabel;
                ExceptionLabel = exceptionLabel;
            }

            public VisualElement Root { get; }

            public Label TimestampLabel { get; }

            public Label LevelLabel { get; }

            public Label CategoryLabel { get; }

            public Label MessageLabel { get; }

            public Label ExceptionLabel { get; }
        }
    }
}
