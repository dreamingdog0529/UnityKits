using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.UI.Testing
{
    public sealed class LayoutFitScanner : IUiLayoutScanner
    {
        public const string ScannerName = "LayoutFit";

        public string Name => ScannerName;

        public void Scan(VisualElement root, UiLayoutScanOptions options, List<UiLayoutViolation> violations)
        {
            Rect viewport = options.ViewportBounds ?? root.worldBound;
            if (!UiLayoutScanHelpers.IsFiniteRect(viewport) || viewport.width <= 0f || viewport.height <= 0f)
                return;

            ScanRecursive(root, root, viewport, options, violations);
        }

        private static void ScanRecursive(
            VisualElement current,
            VisualElement root,
            Rect viewport,
            UiLayoutScanOptions options,
            List<UiLayoutViolation> violations
        )
        {
            if (!UiLayoutScanHelpers.IsVisible(current))
                return;

            if (UiLayoutScanHelpers.IsIgnored(current, ScannerName))
                return;

            if (current != root && !UiLayoutScanHelpers.IsInsideBuiltInControlInternal(current, root))
                InspectElement(current, root, viewport, options, violations);

            int childCount = current.hierarchy.childCount;
            for (int i = 0; i < childCount; i++)
                ScanRecursive(current.hierarchy[i], root, viewport, options, violations);
        }

        private static void InspectElement(
            VisualElement element,
            VisualElement root,
            Rect viewport,
            UiLayoutScanOptions options,
            List<UiLayoutViolation> violations
        )
        {
            Rect bounds = element.worldBound;
            if (!UiLayoutScanHelpers.IsFiniteRect(bounds))
            {
                violations.Add(
                    new UiLayoutViolation(
                        ScannerName,
                        UiLayoutScanHelpers.BuildElementPath(element, root),
                        "要素のレイアウト矩形に NaN または Infinity が含まれている",
                        bounds,
                        viewport
                    )
                );
                return;
            }

            Rect contentRect = element.contentRect;
            bool collapsed =
                bounds.width <= 0f
                || bounds.height <= 0f
                || (
                    UiLayoutScanHelpers.IsFiniteRect(contentRect)
                    && (contentRect.width <= 0f || contentRect.height <= 0f)
                );

            if (IsExpectedNonZeroLeaf(element) && collapsed)
            {
                violations.Add(
                    new UiLayoutViolation(
                        ScannerName,
                        UiLayoutScanHelpers.BuildElementPath(element, root),
                        $"表示中の要素のサイズが 0 に潰れている (world={bounds.width:F1}x{bounds.height:F1}, content={contentRect.width:F1}x{contentRect.height:F1})",
                        bounds,
                        viewport
                    )
                );
                return;
            }

            if (bounds.width <= 0f || bounds.height <= 0f)
                return;

            float bleed = UiLayoutScanHelpers.GetBleedMarginPx(element);
            if (float.IsPositiveInfinity(bleed))
                return;

            ScrollAxisFlags ancestorScroll = UiLayoutScanHelpers.GetEffectiveAncestorScrollAxes(element, root);
            float margin = options.TolerancePx + bleed;

            bool outLeft = (ancestorScroll & ScrollAxisFlags.Horizontal) == 0 && bounds.xMin < viewport.xMin - margin;
            bool outRight = (ancestorScroll & ScrollAxisFlags.Horizontal) == 0 && bounds.xMax > viewport.xMax + margin;
            bool outTop = (ancestorScroll & ScrollAxisFlags.Vertical) == 0 && bounds.yMin < viewport.yMin - margin;
            bool outBottom = (ancestorScroll & ScrollAxisFlags.Vertical) == 0 && bounds.yMax > viewport.yMax + margin;

            if (!outLeft && !outRight && !outTop && !outBottom)
                return;

            string detail =
                $"要素 ({bounds.xMin:F1},{bounds.yMin:F1}..{bounds.xMax:F1},{bounds.yMax:F1}) が画面境界 ({viewport.xMin:F1},{viewport.yMin:F1}..{viewport.xMax:F1},{viewport.yMax:F1}) の外へはみ出している";
            violations.Add(
                new UiLayoutViolation(
                    ScannerName,
                    UiLayoutScanHelpers.BuildElementPath(element, root),
                    detail,
                    bounds,
                    viewport
                )
            );
        }

        private static bool IsExpectedNonZeroLeaf(VisualElement element)
        {
            if (element is TextElement textElement)
                return !string.IsNullOrWhiteSpace(textElement.text);

            return element is Button || UiLayoutScanHelpers.IsLeafBuiltInControl(element);
        }
    }
}
