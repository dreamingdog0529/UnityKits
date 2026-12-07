using UnityEngine.UIElements;

namespace UnityKits.Debug.UI
{
    public sealed class DebugPanelViewOptions
    {
        public PanelSettings? PanelSettings { get; set; }

        public StyleSheet? StyleSheet { get; set; }

        public FontDefinition? FontDefinition { get; set; }

        public int? SortingOrder { get; set; }

        public DebugPanelViewOptions WithPanelSettings(PanelSettings? panelSettings)
        {
            PanelSettings = panelSettings;
            return this;
        }

        public DebugPanelViewOptions WithStyleSheet(StyleSheet? styleSheet)
        {
            StyleSheet = styleSheet;
            return this;
        }

        public DebugPanelViewOptions WithFontDefinition(FontDefinition? fontDefinition)
        {
            FontDefinition = fontDefinition;
            return this;
        }

        public DebugPanelViewOptions WithSortingOrder(int? sortingOrder)
        {
            SortingOrder = sortingOrder;
            return this;
        }
    }
}
