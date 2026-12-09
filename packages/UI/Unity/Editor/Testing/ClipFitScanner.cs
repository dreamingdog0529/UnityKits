using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.UI.Testing
{
    public sealed class ClipFitScanner : IUiLayoutScanner
    {
        public const string ScannerName = "ClipFit";

        public string Name => ScannerName;

        public void Scan(VisualElement root, UiLayoutScanOptions options, List<UiLayoutViolation> violations)
        {
            ScanRecursive(root, root, null, options, violations);
        }

        private static void ScanRecursive(
            VisualElement current,
            VisualElement root,
            VisualElement? activeClipper,
            UiLayoutScanOptions options,
            List<UiLayoutViolation> violations
        )
        {
            if (!UiLayoutScanHelpers.IsVisible(current))
                return;

            if (UiLayoutScanHelpers.IsIgnored(current, ScannerName))
                return;

            if (
                activeClipper != null
                && current != root
                && !UiLayoutScanHelpers.IsInsideBuiltInControlInternal(current, root)
            )
            {
                InspectAgainstClipper(current, activeClipper, root, options, violations);
            }

            VisualElement? nextClipper = activeClipper;
            if (UiLayoutScanHelpers.IsClippingContainer(current))
                nextClipper = current;

            int childCount = current.hierarchy.childCount;
            for (int i = 0; i < childCount; i++)
                ScanRecursive(current.hierarchy[i], root, nextClipper, options, violations);
        }

        private static void InspectAgainstClipper(
            VisualElement element,
            VisualElement clipper,
            VisualElement root,
            UiLayoutScanOptions options,
            List<UiLayoutViolation> violations
        )
        {
            Rect bounds = element.worldBound;
            Rect clipBounds = clipper.worldBound;
            if (!UiLayoutScanHelpers.IsFiniteRect(bounds) || !UiLayoutScanHelpers.IsFiniteRect(clipBounds))
                return;

            if (bounds.width <= 0f || bounds.height <= 0f || clipBounds.width <= 0f || clipBounds.height <= 0f)
                return;

            // ScrollView の内部コンテナ自体はスクロール方向へ伸びるのが正常
            ScrollAxisFlags scrollAxes = UiLayoutScanHelpers.GetScrollAxes(clipper);
            float bleed = UiLayoutScanHelpers.GetBleedMarginPx(element);
            if (float.IsPositiveInfinity(bleed))
                return;

            float margin = options.TolerancePx + bleed;

            bool clipLeft = (scrollAxes & ScrollAxisFlags.Horizontal) == 0 && bounds.xMin < clipBounds.xMin - margin;
            bool clipRight = (scrollAxes & ScrollAxisFlags.Horizontal) == 0 && bounds.xMax > clipBounds.xMax + margin;
            bool clipTop = (scrollAxes & ScrollAxisFlags.Vertical) == 0 && bounds.yMin < clipBounds.yMin - margin;
            bool clipBottom = (scrollAxes & ScrollAxisFlags.Vertical) == 0 && bounds.yMax > clipBounds.yMax + margin;

            if (!clipLeft && !clipRight && !clipTop && !clipBottom)
                return;

            string clipperPath = UiLayoutScanHelpers.BuildElementPath(clipper, root);
            string detail =
                $"親クリップ境界 {clipperPath} ({clipBounds.xMin:F1},{clipBounds.yMin:F1}..{clipBounds.xMax:F1},{clipBounds.yMax:F1}) から要素 ({bounds.xMin:F1},{bounds.yMin:F1}..{bounds.xMax:F1},{bounds.yMax:F1}) がはみ出して見切れている";
            violations.Add(
                new UiLayoutViolation(
                    ScannerName,
                    UiLayoutScanHelpers.BuildElementPath(element, root),
                    detail,
                    bounds,
                    clipBounds
                )
            );
        }
    }
}
