using System;
using R3;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Debug.UI
{
    internal sealed class DebugPanelVisualTree : IDisposable
    {
        internal const string PanelName = "Panel";
        internal const string HeaderName = "Header";
        internal const string RefreshButtonName = "Button_更新";
        internal const string CloseButtonName = "Button_閉じる";

        private readonly DebugPanelModel _model;
        private readonly VisualElement _panel;
        private readonly Label _statusLabel;
        private readonly DebugPanelSectionRenderer _sectionRenderer;
        private readonly DebugPanelControlBuilder _controlBuilder;
        private DisposableBag _disposables;
        private bool _disposed;

        private DebugPanelVisualTree(DebugPanelModel model, VisualElement panel, Label statusLabel, DebugPanelSectionRenderer sectionRenderer, DebugPanelControlBuilder controlBuilder)
        {
            _model = model;
            _panel = panel;
            _statusLabel = statusLabel;
            _sectionRenderer = sectionRenderer;
            _controlBuilder = controlBuilder;

            _model.Snapshot.Subscribe(OnSnapshotChanged).AddTo(ref _disposables);
        }

        public bool IsVisible => _panel.style.display != DisplayStyle.None;

        public string DisplayedSectionText => _sectionRenderer.DisplayedText;

        public Color DisplayedSectionTextColor => _sectionRenderer.DisplayedTextColor;

        public int DisplayedControlCount => _controlBuilder.DisplayedCount;

        public string DisplayedStatusText => _statusLabel.text ?? string.Empty;

        public static DebugPanelVisualTree BuildInto(VisualElement container, DebugPanelModel model, Action onClose, FontDefinition? fontDefinition = null)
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
            uiFactory.ApplyRootFont(container);

            var panel = new VisualElement { name = PanelName };
            panel.AddToClassList("unitykits-debug-panel");
            panel.style.position = Position.Absolute;
            panel.style.left = Length.Percent(2f);
            panel.style.right = Length.Percent(2f);
            panel.style.top = Length.Percent(3f);
            panel.style.bottom = Length.Percent(3f);
            panel.style.paddingLeft = DebugPanelUiFactory.PanelPaddingHorizontal;
            panel.style.paddingRight = DebugPanelUiFactory.PanelPaddingHorizontal;
            panel.style.paddingTop = DebugPanelUiFactory.PanelPaddingVertical;
            panel.style.paddingBottom = DebugPanelUiFactory.PanelPaddingVertical;
            panel.style.flexDirection = FlexDirection.Column;
            panel.style.backgroundColor = DebugPanelUiFactory.PanelBackgroundColor;
            container.Add(panel);

            var header = new VisualElement { name = HeaderName };
            header.AddToClassList("unitykits-debug-panel__header");
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.marginBottom = DebugPanelUiFactory.PanelSpacing;
            panel.Add(header);

            var title = uiFactory.CreateLabel("Title", "デバッグパネル", DebugPanelUiFactory.HeaderFontSize, FontStyle.Bold, TextAnchor.MiddleLeft);
            title.style.marginRight = DebugPanelUiFactory.PanelSpacing;
            header.Add(title);

            var refreshButton = uiFactory.CreateButton("更新", () => model.Refresh(), name: RefreshButtonName);
            refreshButton.style.marginRight = DebugPanelUiFactory.PanelSpacing;
            header.Add(refreshButton);

            var closeButton = uiFactory.CreateButton("閉じる", onClose, name: CloseButtonName);
            header.Add(closeButton);

            var body = new VisualElement { name = "Body" };
            body.AddToClassList("unitykits-debug-panel__body");
            body.style.flexDirection = FlexDirection.Row;
            body.style.flexGrow = 1f;
            body.style.flexShrink = 1f;
            panel.Add(body);

            var sectionScroll = uiFactory.CreateScrollView("SectionScroll");
            sectionScroll.style.width = DebugPanelUiFactory.SectionListPreferredWidth;
            sectionScroll.style.flexShrink = 0f;
            sectionScroll.style.marginRight = DebugPanelUiFactory.PanelSpacing;
            body.Add(sectionScroll);

            var right = new VisualElement { name = "Right" };
            right.AddToClassList("unitykits-debug-panel__right");
            right.style.flexDirection = FlexDirection.Column;
            right.style.flexGrow = 1f;
            right.style.flexShrink = 1f;
            body.Add(right);

            var controlScroll = uiFactory.CreateScrollView("ControlScroll");
            controlScroll.style.flexGrow = 1f;
            controlScroll.style.flexShrink = 1f;
            controlScroll.style.marginBottom = DebugPanelUiFactory.PanelSpacing;
            right.Add(controlScroll);

            var textScroll = uiFactory.CreateScrollView("TextScroll");
            textScroll.style.flexGrow = 1f;
            textScroll.style.flexShrink = 1f;
            textScroll.style.marginBottom = DebugPanelUiFactory.PanelSpacing;
            right.Add(textScroll);

            var sectionText = uiFactory.CreateLabel("SectionText", string.Empty, DebugPanelUiFactory.BodyFontSize, FontStyle.Normal, TextAnchor.UpperLeft);
            textScroll.Add(sectionText);

            var statusLabel = uiFactory.CreateLabel("Status", string.Empty, DebugPanelUiFactory.BodyFontSize, FontStyle.Normal, TextAnchor.MiddleLeft);
            statusLabel.style.color = DebugPanelUiFactory.ErrorTextColor;
            statusLabel.style.minHeight = DebugPanelUiFactory.StatusPreferredHeight;
            statusLabel.style.flexShrink = 0f;
            right.Add(statusLabel);

            DebugPanelVisualTree? tree = null;
            var sectionRenderer = new DebugPanelSectionRenderer(uiFactory, sectionScroll.contentContainer, sectionText);
            var controlBuilder = new DebugPanelControlBuilder(uiFactory, model, controlScroll.contentContainer, (r, refresh) => tree?.ApplyResult(r, refresh));
            tree = new DebugPanelVisualTree(model, panel, statusLabel, sectionRenderer, controlBuilder);
            return tree;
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
            _disposables.Dispose();
        }

        private void OnSnapshotChanged(DebugSnapshot snapshot)
        {
            if (_disposed || !IsVisible)
                return;

            _sectionRenderer.Render(snapshot.Sections);
            _controlBuilder.Render(snapshot.Controls);
        }

        private void ApplyResult(DebugControlResult result, bool refreshAfter)
        {
            if (_disposed)
                return;

            _statusLabel.text = result.IsSuccess ? string.Empty : result.ErrorMessage ?? result.Error.ToString();
            if (refreshAfter)
                _model.Refresh();
        }
    }
}
