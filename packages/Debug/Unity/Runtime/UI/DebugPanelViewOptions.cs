using UnityEngine.UIElements;

namespace UnityKits.Debug.UI
{
    public sealed class DebugPanelViewOptions
    {
        public PanelSettings? PanelSettings { get; set; }

        public StyleSheet? StyleSheet { get; set; }

        public FontDefinition? FontDefinition { get; set; }

        public int? SortingOrder { get; set; }
    }
}
