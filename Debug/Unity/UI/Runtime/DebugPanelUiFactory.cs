using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace UnityKits.Debug.UI
{
    internal sealed class DebugPanelUiFactory
    {
        internal const float ReferenceResolutionWidth = 1920f;
        internal const float ReferenceResolutionHeight = 1080f;
        internal const float MatchWidthOrHeight = 0.5f;

        internal const float PanelAnchorMinX = 0.02f;
        internal const float PanelAnchorMinY = 0.03f;
        internal const float PanelAnchorMaxX = 0.98f;
        internal const float PanelAnchorMaxY = 0.97f;

        internal const int PanelPaddingHorizontal = 20;
        internal const int PanelPaddingVertical = 16;
        internal const float PanelSpacing = 12f;

        internal const float HeaderFontSize = 26f;
        internal const float ButtonFontSize = 22f;
        internal const float BodyFontSize = 20f;

        internal const float SectionListPreferredWidth = 360f;
        internal const float StatusPreferredHeight = 32f;
        internal const float ControlRowPreferredHeight = 52f;
        internal const float ControlRowSpacing = 10f;
        internal const float WidgetPreferredHeight = 44f;
        internal const float TogglePreferredWidth = 52f;
        internal const float SliderValuePreferredWidth = 110f;
        internal const float SliderBackgroundAnchorMinY = 0.25f;
        internal const float SliderBackgroundAnchorMaxY = 0.75f;
        internal const float SliderHandleWidth = 28f;
        internal const float FlexibleWeight = 1f;
        internal const float CenterPivot = 0.5f;

        internal const int ScrollContentPadding = 8;
        internal const float ScrollContentSpacing = 8f;

        internal static Color PanelBackgroundColor { get; } = new(0.08f, 0.08f, 0.1f, 0.97f);

        internal static Color ButtonBackgroundColor { get; } = new(0.22f, 0.22f, 0.26f, 1f);

        internal static Color ErrorButtonBackgroundColor { get; } = new(0.45f, 0.18f, 0.18f, 1f);

        internal static Color InputBackgroundColor { get; } = new(0.15f, 0.15f, 0.18f, 1f);

        internal static Color ViewportBackgroundColor { get; } = new(0f, 0f, 0f, 0.35f);

        internal static Color ToggleCheckmarkColor { get; } = new(0.45f, 0.75f, 0.45f, 1f);

        internal static Color SliderFillColor { get; } = new(0.45f, 0.65f, 0.9f, 1f);

        internal static Color DefaultTextColor { get; } = Color.white;

        internal static Color ErrorTextColor { get; } = new(1f, 0.55f, 0.45f, 1f);

        private readonly TMP_FontAsset? _fontAsset;

        public DebugPanelUiFactory(TMP_FontAsset? fontAsset)
        {
            _fontAsset = fontAsset;
        }

        public GameObject CreateUiObject(string name, Transform parent)
        {
            var gameObject = new GameObject(name, typeof(RectTransform));
            gameObject.transform.SetParent(parent, false);
            return gameObject;
        }

        public TextMeshProUGUI CreateText(string name, Transform parent, float fontSize, FontStyles fontStyle)
        {
            var gameObject = CreateUiObject(name, parent);
            var text = gameObject.AddComponent<TextMeshProUGUI>();
            if (_fontAsset != null)
                text.font = _fontAsset;

            text.fontSize = fontSize;
            text.fontStyle = fontStyle;
            text.alignment = TextAlignmentOptions.Center;
            text.color = DefaultTextColor;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.raycastTarget = false;
            return text;
        }

        public (Button Button, TextMeshProUGUI Label) CreateButton(Transform parent, string text, Action onClick, Color? backgroundColor = null)
        {
            var gameObject = CreateUiObject("Button_" + text, parent);
            var image = gameObject.AddComponent<Image>();
            image.color = backgroundColor ?? ButtonBackgroundColor;
            var button = gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => onClick());

            var label = CreateText("Label", gameObject.transform, ButtonFontSize, FontStyles.Normal);
            label.text = text;
            Stretch(label.rectTransform);

            var layout = gameObject.AddComponent<LayoutElement>();
            layout.preferredHeight = WidgetPreferredHeight;
            layout.flexibleWidth = FlexibleWeight;

            return (button, label);
        }

        public (GameObject Root, Transform Content) CreateScrollView(Transform parent, bool withLayout)
        {
            var scrollObject = CreateUiObject("Scroll", parent);
            var scrollRect = scrollObject.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;

            var viewport = CreateUiObject("Viewport", scrollObject.transform);
            var viewportRect = viewport.GetComponent<RectTransform>();
            Stretch(viewportRect);
            viewport.AddComponent<Image>().color = ViewportBackgroundColor;
            viewport.AddComponent<RectMask2D>();

            var content = CreateUiObject("Content", viewport.transform);
            var contentRect = content.GetComponent<RectTransform>();
            StretchHorizontal(contentRect);
            var fitter = content.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            if (withLayout)
            {
                var contentLayout = content.AddComponent<VerticalLayoutGroup>();
                contentLayout.padding = new RectOffset(ScrollContentPadding, ScrollContentPadding, ScrollContentPadding, ScrollContentPadding);
                contentLayout.spacing = ScrollContentSpacing;
                contentLayout.childControlWidth = true;
                contentLayout.childForceExpandWidth = true;
                contentLayout.childControlHeight = true;
                contentLayout.childForceExpandHeight = false;
            }

            scrollRect.viewport = viewportRect;
            scrollRect.content = contentRect;

            return (scrollObject, content.transform);
        }

        public static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        public static void StretchHorizontal(RectTransform rect)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(CenterPivot, 1f);
        }

        public static void ClearChildren(Transform parent)
        {
            for (var i = parent.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.Destroy(parent.GetChild(i).gameObject);
            }
        }
    }
}
