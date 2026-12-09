using UnityEngine;

namespace UnityKits.UI.Testing
{
    public sealed class UiLayoutScanOptions
    {
        public float TolerancePx { get; set; } = 1.5f;

        public float MinOverlapAreaPx { get; set; } = 4f;

        public bool CheckTextFit { get; set; } = true;

        public bool CheckClipFit { get; set; } = true;

        public bool CheckLayoutFit { get; set; } = true;

        public bool CheckOverlap { get; set; } = true;

        public Rect? ViewportBounds { get; set; }
    }
}
