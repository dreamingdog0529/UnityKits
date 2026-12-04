using System;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace UnityKits.Debug.UI
{
    public sealed class DebugPanelView : MonoBehaviour
    {
        // ログビューアより手前に置き、両方を開いても操作側が触れるようにする
        public const int DefaultSortingOrder = 2001;

        private DebugPanelModel? _model;
        private DisposableBag _disposables;
        private Canvas? _canvas;
        private GameObject? _panel;
        private TextMeshProUGUI? _statusText;
        private DebugPanelSectionRenderer? _sectionRenderer;
        private DebugPanelControlBuilder? _controlBuilder;
        private int _sortingOrder = DefaultSortingOrder;
        private bool _initialized;

        public bool IsVisible => _panel != null && _panel.activeSelf;

        public int SortingOrder
        {
            get => _sortingOrder;
            set
            {
                _sortingOrder = value;
                if (_canvas != null)
                {
                    _canvas.sortingOrder = value;
                }
            }
        }

        internal string DisplayedSectionText => _sectionRenderer is not null ? _sectionRenderer.DisplayedText : string.Empty;

        internal Color DisplayedSectionTextColor => _sectionRenderer is not null ? _sectionRenderer.DisplayedTextColor : DebugPanelUiFactory.DefaultTextColor;

        internal int DisplayedControlCount => _controlBuilder is not null ? _controlBuilder.DisplayedCount : 0;

        internal string DisplayedStatusText => _statusText != null ? _statusText.text : string.Empty;

        internal int CanvasSortingOrder => _canvas != null ? _canvas.sortingOrder : _sortingOrder;

        public void Initialize(DebugPanelModel model, TMP_FontAsset? fontAsset = null)
        {
            if (model is null)
                throw new ArgumentNullException(nameof(model));
            if (_initialized)
                throw new InvalidOperationException("DebugPanelView is already initialized.");

            _initialized = true;
            _model = model;

            var uiFactory = new DebugPanelUiFactory(fontAsset);
            BuildUi(uiFactory);
            Hide();

            _model.Snapshot.Subscribe(OnSnapshotChanged).AddTo(ref _disposables);
        }

        public void Show()
        {
            if (_panel == null)
                return;

            _panel.SetActive(true);
            _model?.Refresh();
        }

        public void Hide()
        {
            if (_panel != null)
                _panel.SetActive(false);
        }

        public void Toggle()
        {
            if (IsVisible)
                Hide();
            else
                Show();
        }

        private void OnDestroy() => _disposables.Dispose();

        private void BuildUi(DebugPanelUiFactory uiFactory)
        {
            _canvas = gameObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = _sortingOrder;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(DebugPanelUiFactory.ReferenceResolutionWidth, DebugPanelUiFactory.ReferenceResolutionHeight);
            scaler.matchWidthOrHeight = DebugPanelUiFactory.MatchWidthOrHeight;

            gameObject.AddComponent<GraphicRaycaster>();

            _panel = uiFactory.CreateUiObject("Panel", transform);
            var panelRect = _panel.GetComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(DebugPanelUiFactory.PanelAnchorMinX, DebugPanelUiFactory.PanelAnchorMinY);
            panelRect.anchorMax = new Vector2(DebugPanelUiFactory.PanelAnchorMaxX, DebugPanelUiFactory.PanelAnchorMaxY);
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;
            _panel.AddComponent<Image>().color = DebugPanelUiFactory.PanelBackgroundColor;

            var panelLayout = _panel.AddComponent<VerticalLayoutGroup>();
            panelLayout.padding = new RectOffset(DebugPanelUiFactory.PanelPaddingHorizontal, DebugPanelUiFactory.PanelPaddingHorizontal, DebugPanelUiFactory.PanelPaddingVertical, DebugPanelUiFactory.PanelPaddingVertical);
            panelLayout.spacing = DebugPanelUiFactory.PanelSpacing;
            panelLayout.childControlWidth = true;
            panelLayout.childForceExpandWidth = true;
            panelLayout.childControlHeight = true;
            panelLayout.childForceExpandHeight = false;

            BuildHeader(uiFactory, _panel.transform);
            BuildBody(uiFactory, _panel.transform);
        }

        private void BuildHeader(DebugPanelUiFactory uiFactory, Transform parent)
        {
            var header = uiFactory.CreateUiObject("Header", parent);
            var layout = header.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = DebugPanelUiFactory.PanelSpacing;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;

            var title = uiFactory.CreateText("Title", header.transform, DebugPanelUiFactory.HeaderFontSize, FontStyles.Bold);
            title.text = "デバッグパネル";
            title.alignment = TextAlignmentOptions.Left;

            uiFactory.CreateButton(header.transform, "更新", () => _model?.Refresh());
            uiFactory.CreateButton(header.transform, "閉じる", Hide);
        }

        private void BuildBody(DebugPanelUiFactory uiFactory, Transform parent)
        {
            var body = uiFactory.CreateUiObject("Body", parent);
            var bodyLayoutElement = body.AddComponent<LayoutElement>();
            bodyLayoutElement.flexibleHeight = DebugPanelUiFactory.FlexibleWeight;
            var bodyLayout = body.AddComponent<HorizontalLayoutGroup>();
            bodyLayout.spacing = DebugPanelUiFactory.PanelSpacing;
            bodyLayout.childControlWidth = true;
            bodyLayout.childForceExpandWidth = false;
            bodyLayout.childControlHeight = true;
            bodyLayout.childForceExpandHeight = true;

            var (sectionScroll, sectionContent) = uiFactory.CreateScrollView(body.transform, withLayout: true);
            var sectionLayoutElement = sectionScroll.AddComponent<LayoutElement>();
            sectionLayoutElement.preferredWidth = DebugPanelUiFactory.SectionListPreferredWidth;
            sectionLayoutElement.flexibleHeight = DebugPanelUiFactory.FlexibleWeight;

            var right = uiFactory.CreateUiObject("Right", body.transform);
            var rightLayoutElement = right.AddComponent<LayoutElement>();
            rightLayoutElement.flexibleWidth = DebugPanelUiFactory.FlexibleWeight;
            rightLayoutElement.flexibleHeight = DebugPanelUiFactory.FlexibleWeight;
            var rightLayout = right.AddComponent<VerticalLayoutGroup>();
            rightLayout.spacing = DebugPanelUiFactory.PanelSpacing;
            rightLayout.childControlWidth = true;
            rightLayout.childForceExpandWidth = true;
            rightLayout.childControlHeight = true;
            rightLayout.childForceExpandHeight = false;

            var (controlScroll, controlContent) = uiFactory.CreateScrollView(right.transform, withLayout: true);
            var controlLayoutElement = controlScroll.AddComponent<LayoutElement>();
            controlLayoutElement.flexibleHeight = DebugPanelUiFactory.FlexibleWeight;

            var (textScroll, textContent) = uiFactory.CreateScrollView(right.transform, withLayout: false);
            var textLayoutElement = textScroll.AddComponent<LayoutElement>();
            textLayoutElement.flexibleHeight = DebugPanelUiFactory.FlexibleWeight;

            var sectionText = uiFactory.CreateText("SectionText", textContent, DebugPanelUiFactory.BodyFontSize, FontStyles.Normal);
            sectionText.alignment = TextAlignmentOptions.TopLeft;
            DebugPanelUiFactory.StretchHorizontal(sectionText.rectTransform);

            _statusText = uiFactory.CreateText("Status", right.transform, DebugPanelUiFactory.BodyFontSize, FontStyles.Normal);
            _statusText.alignment = TextAlignmentOptions.Left;
            _statusText.color = DebugPanelUiFactory.ErrorTextColor;
            var statusLayoutElement = _statusText.gameObject.AddComponent<LayoutElement>();
            statusLayoutElement.preferredHeight = DebugPanelUiFactory.StatusPreferredHeight;

            _sectionRenderer = new DebugPanelSectionRenderer(uiFactory, sectionContent, sectionText);
            _controlBuilder = new DebugPanelControlBuilder(uiFactory, _model!, controlContent, ApplyResult);
        }

        private void OnSnapshotChanged(DebugSnapshot snapshot)
        {
            if (!IsVisible || _sectionRenderer is null || _controlBuilder is null)
                return;

            _sectionRenderer.Render(snapshot.Sections);
            _controlBuilder.Render(snapshot.Controls);
        }

        private void ApplyResult(DebugControlResult result, bool refreshAfter)
        {
            if (_statusText != null)
            {
                _statusText.text = result.IsSuccess ? string.Empty : result.ErrorMessage ?? result.Error.ToString();
            }

            if (refreshAfter)
            {
                _model?.Refresh();
            }
        }
    }
}
