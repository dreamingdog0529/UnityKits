using UnityEngine.UIElements;

namespace UnityKits.Logging.UI
{
    public sealed class LogViewerViewOptions
    {
        public PanelSettings? PanelSettings { get; set; }

        public StyleSheet? StyleSheet { get; set; }

        public FontDefinition? FontDefinition { get; set; }

        public int? SortingOrder { get; set; }
    }
}
