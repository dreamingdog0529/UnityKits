using UnityEngine.UIElements;

namespace UnityKits.Debug.UI
{
    public sealed class DebugPanelViewOptions
    {
        public PanelSettings? PanelSettings { get; init; }

        public StyleSheet? StyleSheet { get; init; }

        public FontDefinition? FontDefinition { get; init; }

        public int? SortingOrder { get; init; }
    }
}
