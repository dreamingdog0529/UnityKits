using UnityEngine.UIElements;

namespace UnityKits.Logging.UI
{
    public sealed class LogViewerViewOptions
    {
        public PanelSettings? PanelSettings { get; set; }

        public StyleSheet? StyleSheet { get; set; }

        public FontDefinition? FontDefinition { get; set; }

        public int? SortingOrder { get; set; }

        public LogViewerViewOptions WithPanelSettings(PanelSettings panelSettings)
        {
            PanelSettings = panelSettings;
            return this;
        }

        public LogViewerViewOptions WithStyleSheet(StyleSheet styleSheet)
        {
            StyleSheet = styleSheet;
            return this;
        }

        public LogViewerViewOptions WithFontDefinition(FontDefinition fontDefinition)
        {
            FontDefinition = fontDefinition;
            return this;
        }

        public LogViewerViewOptions WithSortingOrder(int sortingOrder)
        {
            SortingOrder = sortingOrder;
            return this;
        }
    }
}
