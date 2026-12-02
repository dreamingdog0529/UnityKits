#nullable enable
using System;
using System.Globalization;
using System.Text.Json;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DebugContracts.UI
{
    /// <summary>
    /// 登録済みのデバッグ状態と操作要素を表示するゲーム内パネル。
    /// uGUI の階層はコードで構築する。表示のたびに <see cref="DebugPanelModel"/> の現在内容で描き直す
    /// </summary>
    public sealed class DebugPanelView : MonoBehaviour
    {
        // ログビューア（2000）より手前に置き、両方を開いても操作側が触れるようにする
        private const int CanvasSortingOrder = 2001;

        private DebugPanelModel? _model;
        private DisposableBag _disposables;
        private GameObject? _panel;
        private Transform? _sectionList;
        private Transform? _controlList;
        private TextMeshProUGUI? _sectionText;
        private TextMeshProUGUI? _statusText;
        private int _selectedSection;

        public bool IsVisible => _panel != null && _panel.activeSelf;

        /// <summary>現在表示しているセクション本文（テスト用）</summary>
        internal string DisplayedSectionText => _sectionText != null ? _sectionText.text : string.Empty;

        /// <summary>現在表示している操作要素の行数（テスト用）</summary>
        internal int DisplayedControlCount => _controlList != null ? _controlList.childCount : 0;

        /// <summary>モデルを接続して UI を構築する。生成直後に1回だけ呼ぶ</summary>
        public void Initialize(DebugPanelModel model)
        {
            _model = model ?? throw new ArgumentNullException(nameof(model));
            BuildUi();
            _model.Changed.Subscribe(_ => Refresh()).AddTo(ref _disposables);
            Hide();
        }

        /// <summary>パネルを表示し、最新の内容に描き直す</summary>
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

        private void BuildUi()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = CanvasSortingOrder;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();

            _panel = CreateUiObject("Panel", transform);
            var panelRect = _panel.GetComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0.02f, 0.03f);
            panelRect.anchorMax = new Vector2(0.98f, 0.97f);
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;
            _panel.AddComponent<Image>().color = new Color(0.08f, 0.08f, 0.1f, 0.97f);

            var panelLayout = _panel.AddComponent<VerticalLayoutGroup>();
            panelLayout.padding = new RectOffset(20, 20, 16, 16);
            panelLayout.spacing = 12f;
            panelLayout.childControlWidth = true;
            panelLayout.childForceExpandWidth = true;
            panelLayout.childControlHeight = true;
            panelLayout.childForceExpandHeight = false;

            BuildHeader(_panel.transform);
            BuildBody(_panel.transform);
        }

        private void BuildHeader(Transform parent)
        {
            var header = CreateUiObject("Header", parent);
            var layout = header.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 12f;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;

            var title = CreateText("Title", header.transform, 26f, FontStyles.Bold);
            title.text = "デバッグパネル";
            title.alignment = TextAlignmentOptions.Left;

            CreateButtonLabel(header.transform, "更新", () => _model?.Refresh());
            CreateButtonLabel(header.transform, "閉じる", Hide);
        }

        private void BuildBody(Transform parent)
        {
            var body = CreateUiObject("Body", parent);
            var bodyLayoutElement = body.AddComponent<LayoutElement>();
            bodyLayoutElement.flexibleHeight = 1f;
            var bodyLayout = body.AddComponent<HorizontalLayoutGroup>();
            bodyLayout.spacing = 12f;
            bodyLayout.childControlWidth = true;
            bodyLayout.childForceExpandWidth = false;
            bodyLayout.childControlHeight = true;
            bodyLayout.childForceExpandHeight = true;

            var (sectionScroll, sectionContent) = CreateScrollView(body.transform, withLayout: true);
            var sectionLayoutElement = sectionScroll.AddComponent<LayoutElement>();
            sectionLayoutElement.preferredWidth = 360f;
            sectionLayoutElement.flexibleHeight = 1f;
            _sectionList = sectionContent;

            var right = CreateUiObject("Right", body.transform);
            var rightLayoutElement = right.AddComponent<LayoutElement>();
            rightLayoutElement.flexibleWidth = 1f;
            rightLayoutElement.flexibleHeight = 1f;
            var rightLayout = right.AddComponent<VerticalLayoutGroup>();
            rightLayout.spacing = 12f;
            rightLayout.childControlWidth = true;
            rightLayout.childForceExpandWidth = true;
            rightLayout.childControlHeight = true;
            rightLayout.childForceExpandHeight = false;

            var (controlScroll, controlContent) = CreateScrollView(right.transform, withLayout: true);
            var controlLayoutElement = controlScroll.AddComponent<LayoutElement>();
            controlLayoutElement.flexibleHeight = 1f;
            _controlList = controlContent;

            var (textScroll, textContent) = CreateScrollView(right.transform, withLayout: false);
            var textLayoutElement = textScroll.AddComponent<LayoutElement>();
            textLayoutElement.flexibleHeight = 1f;

            _sectionText = CreateText("SectionText", textContent, 20f, FontStyles.Normal);
            _sectionText.alignment = TextAlignmentOptions.TopLeft;
            StretchHorizontal(_sectionText.GetComponent<RectTransform>());

            _statusText = CreateText("Status", right.transform, 20f, FontStyles.Normal);
            _statusText.alignment = TextAlignmentOptions.Left;
            _statusText.color = new Color(1f, 0.55f, 0.45f, 1f);
            var statusLayoutElement = _statusText.gameObject.AddComponent<LayoutElement>();
            statusLayoutElement.preferredHeight = 32f;
        }

        private void Refresh()
        {
            if (_model == null || _sectionList == null || _controlList == null || !IsVisible)
                return;

            RebuildSectionButtons();
            RebuildControlRows();
            UpdateSectionText();
        }

        private void RebuildSectionButtons()
        {
            var model = _model!;
            ClearChildren(_sectionList!);

            for (var i = 0; i < model.Sections.Count; i++)
            {
                var index = i;
                CreateButtonLabel(_sectionList!, model.Sections[i].Name, () =>
                {
                    _selectedSection = index;
                    UpdateSectionText();
                });
            }
        }

        private void RebuildControlRows()
        {
            var model = _model!;
            ClearChildren(_controlList!);

            foreach (var descriptor in model.Controls)
            {
                BuildControlRow(descriptor);
            }
        }

        private void BuildControlRow(DebugControlDescriptor descriptor)
        {
            var row = CreateUiObject("Control_" + descriptor.Id, _controlList!);
            var layout = row.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 10f;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = false;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            var rowLayout = row.AddComponent<LayoutElement>();
            rowLayout.preferredHeight = 52f;

            var nameText = CreateText("Name", row.transform, 20f, FontStyles.Normal);
            nameText.text = descriptor.Label ?? descriptor.Id;
            nameText.alignment = TextAlignmentOptions.Left;
            var nameLayout = nameText.gameObject.AddComponent<LayoutElement>();
            nameLayout.flexibleWidth = 1f;

            switch (descriptor.Kind)
            {
                case DebugControlKind.Button when Has(descriptor, DebugControlOperations.Invoke):
                    CreateButtonLabel(row.transform, "実行", () => ApplyResult(_model!.InvokeControl(descriptor.Id), refreshAfter: true));
                    break;
                case DebugControlKind.Toggle when Has(descriptor, DebugControlOperations.SetValue):
                    BuildToggle(row.transform, descriptor);
                    break;
                case DebugControlKind.Slider when Has(descriptor, DebugControlOperations.SetValue) && descriptor.Spec is SliderSpec sliderSpec:
                    BuildSlider(row.transform, descriptor, sliderSpec);
                    break;
                case DebugControlKind.Select when Has(descriptor, DebugControlOperations.SetValue) && descriptor.Spec is SelectSpec selectSpec && selectSpec.Options.Count > 0:
                    BuildSelect(row.transform, descriptor, selectSpec);
                    break;
                case DebugControlKind.Input when Has(descriptor, DebugControlOperations.SetValue):
                    BuildInput(row.transform, descriptor);
                    break;
                default:
                    BuildValueDisplay(row.transform, descriptor);
                    break;
            }

            if (descriptor.Kind == DebugControlKind.Dialog && Has(descriptor, DebugControlOperations.Close))
            {
                CreateButtonLabel(row.transform, "閉じる", () => ApplyResult(_model!.CloseControl(descriptor.Id), refreshAfter: true));
            }
        }

        private void BuildToggle(Transform parent, DebugControlDescriptor descriptor)
        {
            var model = _model!;
            var gameObject = CreateUiObject("Toggle", parent);
            var image = gameObject.AddComponent<Image>();
            image.color = new Color(0.22f, 0.22f, 0.26f, 1f);
            var toggle = gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = image;

            var checkmarkObject = CreateUiObject("Checkmark", gameObject.transform);
            var checkmark = checkmarkObject.AddComponent<Image>();
            checkmark.color = new Color(0.45f, 0.75f, 0.45f, 1f);
            Stretch(checkmarkObject.GetComponent<RectTransform>());
            toggle.graphic = checkmark;

            var layout = gameObject.AddComponent<LayoutElement>();
            layout.preferredWidth = 52f;
            layout.preferredHeight = 44f;

            toggle.SetIsOnWithoutNotify(descriptor.Value is { } value && value.ValueKind == JsonValueKind.True);
            toggle.interactable = descriptor.Interactable;
            toggle.onValueChanged.AddListener(isOn => ApplyResult(model.SetControlValue(descriptor.Id, DebugControlValue.Of(isOn)), refreshAfter: true));
        }

        private void BuildSlider(Transform parent, DebugControlDescriptor descriptor, SliderSpec spec)
        {
            var model = _model!;
            var gameObject = CreateUiObject("Slider", parent);
            var layout = gameObject.AddComponent<LayoutElement>();
            layout.flexibleWidth = 1f;
            layout.preferredHeight = 44f;

            var background = CreateUiObject("Background", gameObject.transform);
            background.AddComponent<Image>().color = new Color(0.22f, 0.22f, 0.26f, 1f);
            var backgroundRect = background.GetComponent<RectTransform>();
            backgroundRect.anchorMin = new Vector2(0f, 0.25f);
            backgroundRect.anchorMax = new Vector2(1f, 0.75f);
            backgroundRect.offsetMin = Vector2.zero;
            backgroundRect.offsetMax = Vector2.zero;

            var fillArea = CreateUiObject("Fill Area", gameObject.transform);
            Stretch(fillArea.GetComponent<RectTransform>());
            var fill = CreateUiObject("Fill", fillArea.transform);
            fill.AddComponent<Image>().color = new Color(0.45f, 0.65f, 0.9f, 1f);
            Stretch(fill.GetComponent<RectTransform>());

            var handleArea = CreateUiObject("Handle Slide Area", gameObject.transform);
            Stretch(handleArea.GetComponent<RectTransform>());
            var handle = CreateUiObject("Handle", handleArea.transform);
            handle.AddComponent<Image>().color = Color.white;
            var handleRect = handle.GetComponent<RectTransform>();
            handleRect.anchorMin = new Vector2(0f, 0f);
            handleRect.anchorMax = new Vector2(0f, 1f);
            handleRect.pivot = new Vector2(0.5f, 0.5f);
            handleRect.sizeDelta = new Vector2(28f, 0f);

            var slider = gameObject.AddComponent<Slider>();
            slider.fillRect = fill.GetComponent<RectTransform>();
            slider.handleRect = handleRect;
            slider.minValue = (float)spec.Min;
            slider.maxValue = (float)spec.Max;
            slider.SetValueWithoutNotify((float)CurrentNumber(descriptor, spec.Min));
            slider.interactable = descriptor.Interactable;

            var valueLabel = CreateText("Value", parent, 20f, FontStyles.Normal);
            valueLabel.text = DebugControlValueText.Format(descriptor.Value);
            var valueLayout = valueLabel.gameObject.AddComponent<LayoutElement>();
            valueLayout.preferredWidth = 110f;

            // ドラッグ中に行を作り直すと操作が途切れるため、スライダーだけは再描画せず値ラベルだけを追従させる
            slider.onValueChanged.AddListener(value =>
            {
                ApplyResult(model.SetControlValue(descriptor.Id, DebugControlValue.Of((double)value)), refreshAfter: false);
                valueLabel.text = value.ToString(CultureInfo.InvariantCulture);
            });
        }

        private void BuildSelect(Transform parent, DebugControlDescriptor descriptor, SelectSpec spec)
        {
            var model = _model!;
            var current = DebugControlValueText.Format(descriptor.Value);
            CreateButtonLabel(parent, current, () =>
            {
                var index = -1;
                for (var i = 0; i < spec.Options.Count; i++)
                {
                    if (spec.Options[i] == current)
                        index = i;
                }

                var next = spec.Options[(index + 1) % spec.Options.Count];
                ApplyResult(model.SetControlValue(descriptor.Id, DebugControlValue.Of(next)), refreshAfter: true);
            });
        }

        private void BuildInput(Transform parent, DebugControlDescriptor descriptor)
        {
            var model = _model!;
            var gameObject = CreateUiObject("Input", parent);
            var image = gameObject.AddComponent<Image>();
            image.color = new Color(0.15f, 0.15f, 0.18f, 1f);
            var layout = gameObject.AddComponent<LayoutElement>();
            layout.flexibleWidth = 1f;
            layout.preferredHeight = 44f;

            var textArea = CreateUiObject("Text Area", gameObject.transform);
            textArea.AddComponent<RectMask2D>();
            Stretch(textArea.GetComponent<RectTransform>());

            var text = CreateText("Text", textArea.transform, 20f, FontStyles.Normal);
            text.alignment = TextAlignmentOptions.Left;
            text.raycastTarget = true;
            Stretch(text.GetComponent<RectTransform>());

            var input = gameObject.AddComponent<TMP_InputField>();
            input.targetGraphic = image;
            input.textViewport = textArea.GetComponent<RectTransform>();
            input.textComponent = text;
            input.text = DebugControlValueText.Format(descriptor.Value);
            input.interactable = descriptor.Interactable;
            input.onEndEdit.AddListener(value => ApplyResult(model.SetControlValue(descriptor.Id, DebugControlValue.Of(value)), refreshAfter: true));
        }

        private void BuildValueDisplay(Transform parent, DebugControlDescriptor descriptor)
        {
            var valueText = CreateText("Value", parent, 20f, FontStyles.Normal);
            valueText.text = DebugControlValueText.Format(descriptor.Value);
            valueText.alignment = TextAlignmentOptions.Right;
        }

        private void ApplyResult(DebugControlResult result, bool refreshAfter)
        {
            if (_statusText != null)
                _statusText.text = result.Success ? string.Empty : result.Error?.Message ?? string.Empty;

            if (refreshAfter)
                _model?.Refresh();
        }

        private void UpdateSectionText()
        {
            if (_model == null || _sectionText == null)
                return;

            if (_model.Sections.Count == 0)
            {
                _sectionText.text = string.Empty;
                return;
            }

            if (_selectedSection >= _model.Sections.Count)
                _selectedSection = 0;

            _sectionText.text = _model.Sections[_selectedSection].Text;
        }

        private static bool Has(DebugControlDescriptor descriptor, DebugControlOperations operation) => descriptor.Operations.HasFlag(operation);

        private static double CurrentNumber(DebugControlDescriptor descriptor, double fallback)
        {
            return descriptor.Value is { } value && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) ? number : fallback;
        }

        private static void ClearChildren(Transform parent)
        {
            for (var i = parent.childCount - 1; i >= 0; i--)
            {
                Destroy(parent.GetChild(i).gameObject);
            }
        }

        private TextMeshProUGUI CreateButtonLabel(Transform parent, string text, Action onClick)
        {
            var gameObject = CreateUiObject("Button_" + text, parent);
            var image = gameObject.AddComponent<Image>();
            image.color = new Color(0.22f, 0.22f, 0.26f, 1f);
            var button = gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => onClick());

            var label = CreateText("Label", gameObject.transform, 22f, FontStyles.Normal);
            label.text = text;
            Stretch(label.GetComponent<RectTransform>());

            var layout = gameObject.AddComponent<LayoutElement>();
            layout.preferredHeight = 44f;
            layout.flexibleWidth = 1f;

            return label;
        }

        private static (GameObject Root, Transform Content) CreateScrollView(Transform parent, bool withLayout)
        {
            var scrollObject = CreateUiObject("Scroll", parent);
            var scrollRect = scrollObject.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;

            var viewport = CreateUiObject("Viewport", scrollObject.transform);
            Stretch(viewport.GetComponent<RectTransform>());
            viewport.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.35f);
            viewport.AddComponent<RectMask2D>();

            var content = CreateUiObject("Content", viewport.transform);
            var contentRect = content.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            var fitter = content.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            if (withLayout)
            {
                var contentLayout = content.AddComponent<VerticalLayoutGroup>();
                contentLayout.padding = new RectOffset(8, 8, 8, 8);
                contentLayout.spacing = 8f;
                contentLayout.childControlWidth = true;
                contentLayout.childForceExpandWidth = true;
                contentLayout.childControlHeight = true;
                contentLayout.childForceExpandHeight = false;
            }

            scrollRect.viewport = viewport.GetComponent<RectTransform>();
            scrollRect.content = contentRect;

            return (scrollObject, content.transform);
        }

        private static TextMeshProUGUI CreateText(string name, Transform parent, float fontSize, FontStyles fontStyle)
        {
            var gameObject = CreateUiObject(name, parent);
            var text = gameObject.AddComponent<TextMeshProUGUI>();
            text.fontSize = fontSize;
            text.fontStyle = fontStyle;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Color.white;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.raycastTarget = false;
            return text;
        }

        private static GameObject CreateUiObject(string name, Transform parent)
        {
            var gameObject = new GameObject(name, typeof(RectTransform));
            gameObject.transform.SetParent(parent, false);
            return gameObject;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static void StretchHorizontal(RectTransform rect)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
        }
    }
}
