using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Debug.UI
{
    internal sealed class DebugPanelUiFactory
    {
        internal const int ReferenceResolutionWidth = 1920;
        internal const int ReferenceResolutionHeight = 1080;
        internal const float MatchWidthOrHeight = 0.5f;

        internal const float PanelPaddingHorizontal = 20f;
        internal const float PanelPaddingVertical = 16f;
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
        internal const float ScrollContentPadding = 8f;

        internal static Color PanelBackgroundColor { get; } = new(0.08f, 0.08f, 0.1f, 0.97f);

        internal static Color ButtonBackgroundColor { get; } = new(0.22f, 0.22f, 0.26f, 1f);

        internal static Color ErrorButtonBackgroundColor { get; } = new(0.45f, 0.18f, 0.18f, 1f);

        internal static Color InputBackgroundColor { get; } = new(0.15f, 0.15f, 0.18f, 1f);

        internal static Color ViewportBackgroundColor { get; } = new(0f, 0f, 0f, 0.35f);

        internal static Color DefaultTextColor { get; } = Color.white;

        internal static Color ErrorTextColor { get; } = new(1f, 0.55f, 0.45f, 1f);

        private readonly FontDefinition? _fontDefinition;

        public DebugPanelUiFactory(FontDefinition? fontDefinition = null)
        {
            _fontDefinition = fontDefinition;
        }

        public void ApplyRootFont(VisualElement element)
        {
            if (_fontDefinition is { } font)
                element.style.unityFontDefinition = font;
        }

        public Label CreateLabel(string name, string text, float fontSize, FontStyle fontStyle, TextAnchor alignment)
        {
            var label = new Label(text) { name = name };
            label.AddToClassList("unitykits-debug-panel__label");
            label.style.fontSize = fontSize;
            label.style.unityFontStyleAndWeight = fontStyle;
            label.style.color = DefaultTextColor;
            label.style.unityTextAlign = alignment;
            label.style.whiteSpace = WhiteSpace.Normal;
            label.pickingMode = PickingMode.Ignore;
            return label;
        }

        public Button CreateButton(string text, Action onClick, Color? backgroundColor = null, string? name = null)
        {
            var button = new Button(onClick) { name = name ?? "Button_" + text, text = text };
            button.AddToClassList("unitykits-debug-panel__button");
            button.style.height = WidgetPreferredHeight;
            button.style.flexGrow = 1f;
            button.style.fontSize = ButtonFontSize;
            button.style.color = DefaultTextColor;
            button.style.backgroundColor = backgroundColor ?? ButtonBackgroundColor;
            button.style.borderTopWidth = 0f;
            button.style.borderBottomWidth = 0f;
            button.style.borderLeftWidth = 0f;
            button.style.borderRightWidth = 0f;
            button.style.unityTextAlign = TextAnchor.MiddleCenter;
            return button;
        }

        public ScrollView CreateScrollView(string name)
        {
            var scrollView = new ScrollView(ScrollViewMode.Vertical) { name = name };
            scrollView.AddToClassList("unitykits-debug-panel__scroll");
            scrollView.style.backgroundColor = ViewportBackgroundColor;
            scrollView.style.paddingLeft = ScrollContentPadding;
            scrollView.style.paddingRight = ScrollContentPadding;
            scrollView.style.paddingTop = ScrollContentPadding;
            scrollView.style.paddingBottom = ScrollContentPadding;
            return scrollView;
        }

        public TextField CreateTextField(string initialText, bool isInteractable)
        {
            var field = new TextField { name = "Input", isDelayed = true };
            field.AddToClassList("unitykits-debug-panel__input");
            field.SetValueWithoutNotify(initialText);
            field.SetEnabled(isInteractable);
            field.style.flexGrow = 1f;
            field.style.height = WidgetPreferredHeight;
            field.style.fontSize = BodyFontSize;
            field.style.color = DefaultTextColor;
            field.style.backgroundColor = InputBackgroundColor;
            return field;
        }
    }
}
