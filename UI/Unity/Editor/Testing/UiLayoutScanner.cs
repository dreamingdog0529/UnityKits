using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine.UIElements;

namespace UnityKits.UI.Testing
{
    public static class UiLayoutScanner
    {
        private static readonly TextFitScanner TextFit = new();
        private static readonly ClipFitScanner ClipFit = new();
        private static readonly LayoutFitScanner LayoutFit = new();
        private static readonly OverlapScanner Overlap = new();

        public static IReadOnlyList<UiLayoutViolation> Scan(VisualElement root, UiLayoutScanOptions? options = null)
        {
            if (root is null)
                throw new ArgumentNullException(nameof(root));

            UiLayoutScanOptions effectiveOptions = options ?? new UiLayoutScanOptions();
            var violations = new List<UiLayoutViolation>();

            if (effectiveOptions.CheckTextFit)
                TextFit.Scan(root, effectiveOptions, violations);
            if (effectiveOptions.CheckClipFit)
                ClipFit.Scan(root, effectiveOptions, violations);
            if (effectiveOptions.CheckLayoutFit)
                LayoutFit.Scan(root, effectiveOptions, violations);
            if (effectiveOptions.CheckOverlap)
                Overlap.Scan(root, effectiveOptions, violations);

            return violations;
        }

        public static string FormatReport(
            string targetName,
            int width,
            int height,
            IReadOnlyList<UiLayoutViolation> violations
        )
        {
            var sb = new StringBuilder();
            sb.Append(
                $"レイアウト崩れ検査で {violations.Count} 件の違反を検出した: target={targetName} resolution={width}x{height}"
            );
            for (int i = 0; i < violations.Count; i++)
            {
                sb.AppendLine();
                sb.Append("  - ");
                sb.Append(violations[i].ToString());
            }

            return sb.ToString();
        }
    }
}
