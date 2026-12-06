using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.UI.Testing
{
    public sealed class TextFitScanner : IUiLayoutScanner
    {
        public const string ScannerName = "TextFit";

        public string Name => ScannerName;

        public void Scan(VisualElement root, UiLayoutScanOptions options, List<UiLayoutViolation> violations)
        {
            ScanRecursive(root, root, options, violations);
        }

        private static void ScanRecursive(
            VisualElement current,
            VisualElement root,
            UiLayoutScanOptions options,
            List<UiLayoutViolation> violations
        )
        {
            if (!UiLayoutScanHelpers.IsVisible(current))
                return;

            if (UiLayoutScanHelpers.IsIgnored(current, ScannerName))
                return;

            if (current is TextElement textElement && ShouldInspectText(textElement, root))
                InspectTextElement(textElement, root, options, violations);

            int childCount = current.hierarchy.childCount;
            for (int i = 0; i < childCount; i++)
                ScanRecursive(current.hierarchy[i], root, options, violations);
        }

        private static bool ShouldInspectText(TextElement textElement, VisualElement root)
        {
            if (string.IsNullOrWhiteSpace(textElement.text))
                return false;

            if (textElement.panel == null)
                return false;

            // 入力欄内部のテキストは横スクロール前提のため検査対象外とする
            if (
                UiLayoutScanHelpers.FindAncestor<TextInputBaseField<string>>(textElement) != null
                && textElement.parent != null
                && textElement.parent.name == "unity-text-input"
            )
                return false;

            // 省略記号（ellipsis）が明示されている場合は意図的な切り詰めとみなす
            if (textElement.resolvedStyle.textOverflow == TextOverflow.Ellipsis)
                return false;

            return true;
        }

        private static void InspectTextElement(
            TextElement textElement,
            VisualElement root,
            UiLayoutScanOptions options,
            List<UiLayoutViolation> violations
        )
        {
            Rect contentRect = textElement.contentRect;
            if (!UiLayoutScanHelpers.IsFiniteRect(contentRect))
                return;

            float availableWidth = contentRect.width;
            float availableHeight = contentRect.height;
            if (availableWidth <= 0f || availableHeight <= 0f)
                return;

            WhiteSpace whiteSpace = textElement.resolvedStyle.whiteSpace;
            Vector2 measured =
                whiteSpace == WhiteSpace.NoWrap
                    ? textElement.MeasureTextSize(
                        textElement.text,
                        0f,
                        VisualElement.MeasureMode.Undefined,
                        0f,
                        VisualElement.MeasureMode.Undefined
                    )
                    : textElement.MeasureTextSize(
                        textElement.text,
                        availableWidth,
                        VisualElement.MeasureMode.AtMost,
                        0f,
                        VisualElement.MeasureMode.Undefined
                    );

            if (measured.x <= 0f && measured.y <= 0f)
                return;

            float tolerance = options.TolerancePx;
            bool overflowX = measured.x > availableWidth + tolerance;
            bool overflowY = measured.y > availableHeight + tolerance;

            if (!overflowX && !overflowY)
                return;

            string snippet =
                textElement.text.Length > 32 ? textElement.text.Substring(0, 32) + "..." : textElement.text;
            string detail =
                $"テキスト \"{snippet}\" の必要サイズ ({measured.x:F1}x{measured.y:F1}) が描画領域 ({availableWidth:F1}x{availableHeight:F1}) を超過している";
            violations.Add(
                new UiLayoutViolation(
                    ScannerName,
                    UiLayoutScanHelpers.BuildElementPath(textElement, root),
                    detail,
                    new Rect(textElement.worldBound.x, textElement.worldBound.y, measured.x, measured.y),
                    textElement.worldBound
                )
            );
        }
    }
}
