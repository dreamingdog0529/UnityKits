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

        private const string ResourceRoot = "UnityKits/Debug/";
        private const string StyleSheetPath = ResourceRoot + "DebugPanel";
        private const string PanelTemplatePath = ResourceRoot + "DebugPanel";
        private const string SectionItemTemplatePath = ResourceRoot + "DebugPanelSectionItem";
        private const string ButtonRowTemplatePath = ResourceRoot + "DebugPanelControlRowButton";
        private const string ToggleRowTemplatePath = ResourceRoot + "DebugPanelControlRowToggle";
        private const string SliderRowTemplatePath = ResourceRoot + "DebugPanelControlRowSlider";
        private const string SelectRowTemplatePath = ResourceRoot + "DebugPanelControlRowSelect";
        private const string InputRowTemplatePath = ResourceRoot + "DebugPanelControlRowInput";
        private const string CustomRowTemplatePath = ResourceRoot + "DebugPanelControlRowCustom";

        internal static Color DefaultTextColor { get; } = new(224f / 255f, 232f / 255f, 244f / 255f, 1f);

        internal static Color ErrorTextColor { get; } = new(255f / 255f, 140f / 255f, 115f / 255f, 1f);

        private readonly FontDefinition? _fontDefinition;

        public DebugPanelUiFactory(FontDefinition? fontDefinition = null)
        {
            _fontDefinition = fontDefinition;
        }

        public StyleSheet DefaultStyleSheet { get; } = LoadRequired<StyleSheet>(StyleSheetPath);

        public VisualTreeAsset PanelTemplate { get; } = LoadRequired<VisualTreeAsset>(PanelTemplatePath);

        public VisualTreeAsset SectionItemTemplate { get; } = LoadRequired<VisualTreeAsset>(SectionItemTemplatePath);

        public VisualTreeAsset ButtonRowTemplate { get; } = LoadRequired<VisualTreeAsset>(ButtonRowTemplatePath);

        public VisualTreeAsset ToggleRowTemplate { get; } = LoadRequired<VisualTreeAsset>(ToggleRowTemplatePath);

        public VisualTreeAsset SliderRowTemplate { get; } = LoadRequired<VisualTreeAsset>(SliderRowTemplatePath);

        public VisualTreeAsset SelectRowTemplate { get; } = LoadRequired<VisualTreeAsset>(SelectRowTemplatePath);

        public VisualTreeAsset InputRowTemplate { get; } = LoadRequired<VisualTreeAsset>(InputRowTemplatePath);

        public VisualTreeAsset CustomRowTemplate { get; } = LoadRequired<VisualTreeAsset>(CustomRowTemplatePath);

        public void ApplyRootStyle(VisualElement container)
        {
            if (!container.styleSheets.Contains(DefaultStyleSheet))
                container.styleSheets.Insert(0, DefaultStyleSheet);

            if (_fontDefinition is { } font)
                container.style.unityFontDefinition = font;
        }

        public static VisualElement CloneInto(VisualTreeAsset template, VisualElement parent)
        {
            var container = template.Instantiate();
            if (container.childCount == 0)
                throw new InvalidOperationException(
                    $"UXML template '{template.name}' did not produce any root element."
                );

            var root = container[0];
            parent.Add(root);
            return root;
        }

        private static T LoadRequired<T>(string resourcePath)
            where T : UnityEngine.Object
        {
            var asset = Resources.Load<T>(resourcePath);
            if (asset == null)
                throw new InvalidOperationException(
                    $"Required Debug.UI asset could not be loaded from Resources: '{resourcePath}' ({typeof(T).Name})."
                );

            return asset;
        }
    }
}
