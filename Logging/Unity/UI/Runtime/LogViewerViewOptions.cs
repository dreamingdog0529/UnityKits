using UnityEngine.UIElements;

namespace UnityKits.Logging.UI
{
    public sealed class LogViewerViewOptions
    {
        public PanelSettings? PanelSettings { get; init; }

        public StyleSheet? StyleSheet { get; init; }

        public FontDefinition? FontDefinition { get; init; }

        public int? SortingOrder { get; init; }
    }
}
