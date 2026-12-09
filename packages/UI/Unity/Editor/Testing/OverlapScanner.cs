using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.UI.Testing
{
    public sealed class OverlapScanner : IUiLayoutScanner
    {
        public const string ScannerName = "Overlap";

        public string Name => ScannerName;

        public void Scan(VisualElement root, UiLayoutScanOptions options, List<UiLayoutViolation> violations)
        {
            ScanRecursive(root, root, options, violations);
        }

        private static void ScanRecursive(
            VisualElement container,
            VisualElement root,
            UiLayoutScanOptions options,
            List<UiLayoutViolation> violations
        )
        {
            if (!UiLayoutScanHelpers.IsVisible(container))
                return;

            if (UiLayoutScanHelpers.IsIgnored(container, ScannerName))
                return;

            // 標準コントロール内部（Slider の dragger と tracker 等）の兄弟重なりは除外する
            if (
                !UiLayoutScanHelpers.IsLeafBuiltInControl(container)
                && !UiLayoutScanHelpers.IsInsideBuiltInControlInternal(container, root)
            )
            {
                InspectSiblingOverlaps(container, root, options, violations);
            }

            int childCount = container.hierarchy.childCount;
            for (int i = 0; i < childCount; i++)
                ScanRecursive(container.hierarchy[i], root, options, violations);
        }

        private static void InspectSiblingOverlaps(
            VisualElement container,
            VisualElement root,
            UiLayoutScanOptions options,
            List<UiLayoutViolation> violations
        )
        {
            int childCount = container.hierarchy.childCount;
            if (childCount < 2)
                return;

            var candidates = new List<VisualElement>(childCount);
            for (int i = 0; i < childCount; i++)
            {
                VisualElement child = container.hierarchy[i];
                if (!UiLayoutScanHelpers.IsVisible(child))
                    continue;
                if (UiLayoutScanHelpers.IsIgnored(child, ScannerName))
                    continue;

                Rect bounds = child.worldBound;
                if (!UiLayoutScanHelpers.IsFiniteRect(bounds) || bounds.width <= 0f || bounds.height <= 0f)
                    continue;

                candidates.Add(child);
            }

            float tolerance = options.TolerancePx;
            float minArea = options.MinOverlapAreaPx;

            for (int i = 0; i < candidates.Count; i++)
            {
                VisualElement a = candidates[i];
                Rect rectA = a.worldBound;

                for (int j = i + 1; j < candidates.Count; j++)
                {
                    VisualElement b = candidates[j];
                    Rect rectB = b.worldBound;

                    float overlapX = Mathf.Min(rectA.xMax, rectB.xMax) - Mathf.Max(rectA.xMin, rectB.xMin);
                    if (overlapX <= tolerance)
                        continue;

                    float overlapY = Mathf.Min(rectA.yMax, rectB.yMax) - Mathf.Max(rectA.yMin, rectB.yMin);
                    if (overlapY <= tolerance)
                        continue;

                    if (overlapX * overlapY < minArea)
                        continue;

                    string pathA = UiLayoutScanHelpers.BuildElementPath(a, root);
                    string pathB = UiLayoutScanHelpers.BuildElementPath(b, root);
                    string detail = $"兄弟要素 {pathB} と重なっている（重複 {overlapX:F1}x{overlapY:F1}px）";
                    violations.Add(new UiLayoutViolation(ScannerName, pathA, detail, rectA, rectB));
                }
            }
        }
    }
}
