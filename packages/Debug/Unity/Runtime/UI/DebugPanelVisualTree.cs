using System;
using System.Threading;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.UI
{
    internal sealed class DebugPanelVisualTree : IDisposable
    {
        internal const string PanelName = "Panel";
        internal const string HeaderName = "Header";
        internal const string RefreshButtonName = "Button_更新";
        internal const string CloseButtonName = "Button_閉じる";

        private const string CompactClassName = "unitykits-debug-panel--compact";
        private const string HiddenClassName = "unitykits-debug-panel__hidden";
        private const float CompactWidthThreshold = 1200f;

        private readonly DebugPanelModel _model;
        private readonly VisualElement _panel;
        private readonly Button _refreshButton;
        private readonly Button _closeButton;
        private readonly Action _onRefreshClicked;
        private readonly Action _onCloseClicked;
        private readonly Label _statusLabel;
        private readonly DebugPanelSectionRenderer _sectionRenderer;
        private readonly DebugPanelControlBuilder _controlBuilder;
        private readonly CancellationTokenSource _disposeCts;
        private bool _disposed;

        private DebugPanelVisualTree(
            DebugPanelModel model,
            VisualElement panel,
            Button refreshButton,
            Button closeButton,
            Action onClose,
            Label statusLabel,
            DebugPanelSectionRenderer sectionRenderer,
            DebugPanelControlBuilder controlBuilder,
            CancellationTokenSource disposeCts
        )
        {
            _model = model;
            _panel = panel;
            _refreshButton = refreshButton;
            _closeButton = closeButton;
            _onRefreshClicked = () => _model.Refresh();
            _onCloseClicked = onClose;
            _statusLabel = statusLabel;
            _sectionRenderer = sectionRenderer;
            _controlBuilder = controlBuilder;
            _disposeCts = disposeCts;

            _refreshButton.clicked += _onRefreshClicked;
            _closeButton.clicked += _onCloseClicked;
            _panel.RegisterCallback<GeometryChangedEvent>(OnPanelGeometryChanged);
            _model.SnapshotChanged += OnSnapshotChanged;
            OnSnapshotChanged(_model.Snapshot);
        }

        public bool IsVisible => !_disposed && _panel.style.display != DisplayStyle.None;

        public string DisplayedSectionText => _sectionRenderer.DisplayedText;

        public Color DisplayedSectionTextColor => _sectionRenderer.DisplayedTextColor;

        public int DisplayedControlCount => _controlBuilder.DisplayedCount;

        public string DisplayedStatusText => _statusLabel.text ?? string.Empty;

        public static DebugPanelVisualTree BuildInto(
            VisualElement container,
            DebugPanelModel model,
            Action onClose,
            FontDefinition? fontDefinition = null
        )
        {
            if (container is null)
                throw new ArgumentNullException(nameof(container));
            if (model is null)
                throw new ArgumentNullException(nameof(model));
            if (onClose is null)
                throw new ArgumentNullException(nameof(onClose));

            var uiFactory = new DebugPanelUiFactory(fontDefinition);
            container.style.flexGrow = 1f;
            container.style.width = Length.Percent(100f);
            container.style.height = Length.Percent(100f);
            uiFactory.ApplyRootStyle(container);

            var panel = DebugPanelUiFactory.CloneInto(uiFactory.PanelTemplate, container);
            var refreshButton = panel.Q<Button>(RefreshButtonName)
                ?? throw new InvalidOperationException(
                    $"Missing required button '{RefreshButtonName}' in DebugPanel UXML."
                );
            var closeButton = panel.Q<Button>(CloseButtonName)
                ?? throw new InvalidOperationException(
                    $"Missing required button '{CloseButtonName}' in DebugPanel UXML."
                );
            var sectionScroll = panel.Q<ScrollView>("SectionScroll")
                ?? throw new InvalidOperationException(
                    "Missing required ScrollView 'SectionScroll' in DebugPanel UXML."
                );
            var controlScroll = panel.Q<ScrollView>("ControlScroll")
                ?? throw new InvalidOperationException(
                    "Missing required ScrollView 'ControlScroll' in DebugPanel UXML."
                );
            var sectionText = panel.Q<Label>("SectionText")
                ?? throw new InvalidOperationException("Missing required Label 'SectionText' in DebugPanel UXML.");
            var statusLabel = panel.Q<Label>("Status")
                ?? throw new InvalidOperationException("Missing required Label 'Status' in DebugPanel UXML.");

            statusLabel.AddToClassList(HiddenClassName);

            DebugPanelVisualTree? tree = null;
            var disposeCts = new CancellationTokenSource();
            try
            {
                var sectionRenderer = new DebugPanelSectionRenderer(
                    uiFactory,
                    sectionScroll.contentContainer,
                    sectionText
                );
                var controlBuilder = new DebugPanelControlBuilder(
                    uiFactory,
                    model,
                    controlScroll.contentContainer,
                    (r, refresh) => tree?.ApplyResult(r, refresh),
                    disposeCts.Token
                );
                tree = new DebugPanelVisualTree(
                    model,
                    panel,
                    refreshButton,
                    closeButton,
                    onClose,
                    statusLabel,
                    sectionRenderer,
                    controlBuilder,
                    disposeCts
                );
                return tree;
            }
            catch
            {
                disposeCts.Dispose();
                throw;
            }
        }

        public void SetVisible(bool visible)
        {
            if (_disposed)
                return;

            _panel.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (visible)
                _model.Refresh();
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _disposeCts.Cancel();
            _disposeCts.Dispose();
            _refreshButton.clicked -= _onRefreshClicked;
            _closeButton.clicked -= _onCloseClicked;
            _panel.UnregisterCallback<GeometryChangedEvent>(OnPanelGeometryChanged);
            _model.SnapshotChanged -= OnSnapshotChanged;
            _panel.RemoveFromHierarchy();
        }

        private void OnPanelGeometryChanged(GeometryChangedEvent evt)
        {
            if (_disposed)
                return;

            var isCompact = evt.newRect.width < CompactWidthThreshold || evt.newRect.width < evt.newRect.height;
            _panel.EnableInClassList(CompactClassName, isCompact);
        }

        private void OnSnapshotChanged(SignalStateSnapshot snapshot)
        {
            if (_disposed || !IsVisible)
            {
                return;
            }

            _sectionRenderer.Render(_model.GetFilteredSections());
            _controlBuilder.Render(_model.GetFilteredNodes());
        }

        private void ApplyResult(SignalCommandResult result, bool refreshAfter)
        {
            if (_disposed)
            {
                return;
            }

            var message = result.IsSuccess
                ? string.Empty
                : result.Result.Message ?? result.Result.ErrorCode ?? result.Status.ToString();
            _statusLabel.text = message;
            _statusLabel.EnableInClassList(HiddenClassName, string.IsNullOrEmpty(message));
            if (refreshAfter)
            {
                _model.Refresh();
            }
        }
    }
}
