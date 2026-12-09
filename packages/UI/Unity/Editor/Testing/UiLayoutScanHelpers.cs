using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.UI.Testing
{
    [Flags]
    internal enum ScrollAxisFlags
    {
        None = 0,
        Horizontal = 1,
        Vertical = 2,
        Both = Horizontal | Vertical,
    }

    internal static class UiLayoutScanHelpers
    {
        public const string IgnorePropertyName = "--uk-scan-ignore";
        public const string BleedPropertyName = "--uk-scan-bleed";
        public const string ScrollAxesPropertyName = "--uk-scan-scroll-axes";

        private static readonly CustomStyleProperty<string> IgnoreProperty = new(IgnorePropertyName);
        private static readonly CustomStyleProperty<string> BleedProperty = new(BleedPropertyName);
        private static readonly CustomStyleProperty<string> ScrollAxesProperty = new(ScrollAxesPropertyName);
        private static readonly MethodInfo? ShouldClipMethod = typeof(VisualElement).GetMethod(
            "ShouldClip",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            Type.EmptyTypes,
            null
        );

        public static bool IsClippingContainer(VisualElement element)
        {
            if (element.style.overflow == Overflow.Hidden)
                return true;

            if (element is ScrollView || element.name == "unity-content-viewport")
                return true;

            if (
                element.panel != null
                && ShouldClipMethod != null
                && ShouldClipMethod.Invoke(element, null) is bool clips
            )
                return clips;

            return false;
        }

        public static bool IsVisible(VisualElement element)
        {
            if (element.style.display == DisplayStyle.None)
                return false;

            if (element.panel != null)
            {
                if (element.resolvedStyle.display == DisplayStyle.None)
                    return false;
                if (element.resolvedStyle.visibility == Visibility.Hidden)
                    return false;
                if (element.resolvedStyle.opacity <= 0.001f)
                    return false;
            }

            return true;
        }

        public static bool IsFiniteRect(Rect rect)
        {
            return !float.IsNaN(rect.x)
                && !float.IsNaN(rect.y)
                && !float.IsNaN(rect.width)
                && !float.IsNaN(rect.height)
                && !float.IsInfinity(rect.x)
                && !float.IsInfinity(rect.y)
                && !float.IsInfinity(rect.width)
                && !float.IsInfinity(rect.height);
        }

        public static bool IsIgnored(VisualElement element, string scannerName)
        {
            if (!element.customStyle.TryGetValue(IgnoreProperty, out string raw) || string.IsNullOrWhiteSpace(raw))
                return false;

            string[] tokens = raw.Split(new[] { ',', ' ', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                string token = tokens[i].Trim();
                if (
                    string.Equals(token, "all", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(token, "*", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(token, "true", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(token, scannerName, StringComparison.OrdinalIgnoreCase)
                )
                {
                    return true;
                }

                if (MatchesShortScannerName(token, scannerName))
                    return true;
            }

            return false;
        }

        private static bool MatchesShortScannerName(string token, string scannerName)
        {
            if (string.Equals(scannerName, TextFitScanner.ScannerName, StringComparison.OrdinalIgnoreCase))
                return string.Equals(token, "text", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(scannerName, ClipFitScanner.ScannerName, StringComparison.OrdinalIgnoreCase))
                return string.Equals(token, "clip", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(scannerName, LayoutFitScanner.ScannerName, StringComparison.OrdinalIgnoreCase))
                return string.Equals(token, "layout", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(scannerName, OverlapScanner.ScannerName, StringComparison.OrdinalIgnoreCase))
                return string.Equals(token, "overlap", StringComparison.OrdinalIgnoreCase);
            return false;
        }

        public static float GetBleedMarginPx(VisualElement element)
        {
            if (!element.customStyle.TryGetValue(BleedProperty, out string raw) || string.IsNullOrWhiteSpace(raw))
                return 0f;

            string trimmed = raw.Trim();
            if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase))
                return float.PositiveInfinity;

            if (trimmed.EndsWith("px", StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed.Substring(0, trimmed.Length - 2).Trim();

            if (float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out float px) && px > 0f)
                return px;

            return 0f;
        }

        public static ScrollAxisFlags GetScrollAxes(VisualElement container)
        {
            ScrollAxisFlags axes = ScrollAxisFlags.None;

            if (
                container.customStyle.TryGetValue(ScrollAxesProperty, out string raw) && !string.IsNullOrWhiteSpace(raw)
            )
            {
                string trimmed = raw.Trim();
                if (string.Equals(trimmed, "both", StringComparison.OrdinalIgnoreCase))
                    axes |= ScrollAxisFlags.Both;
                else if (string.Equals(trimmed, "vertical", StringComparison.OrdinalIgnoreCase))
                    axes |= ScrollAxisFlags.Vertical;
                else if (string.Equals(trimmed, "horizontal", StringComparison.OrdinalIgnoreCase))
                    axes |= ScrollAxisFlags.Horizontal;
            }

            ScrollView? scrollView = container as ScrollView;
            if (scrollView == null && container.name == "unity-content-viewport")
                scrollView = FindAncestor<ScrollView>(container);

            if (scrollView != null)
            {
                switch (scrollView.mode)
                {
                    case ScrollViewMode.Vertical:
                        axes |= ScrollAxisFlags.Vertical;
                        break;
                    case ScrollViewMode.Horizontal:
                        axes |= ScrollAxisFlags.Horizontal;
                        break;
                    case ScrollViewMode.VerticalAndHorizontal:
                        axes |= ScrollAxisFlags.Both;
                        break;
                }
            }

            return axes;
        }

        public static ScrollAxisFlags GetEffectiveAncestorScrollAxes(VisualElement element, VisualElement stopAtRoot)
        {
            ScrollAxisFlags axes = ScrollAxisFlags.None;
            VisualElement? current = element.parent;
            while (current != null)
            {
                axes |= GetScrollAxes(current);
                if (current == stopAtRoot)
                    break;
                current = current.parent;
            }

            return axes;
        }

        public static bool IsInsideBuiltInControlInternal(VisualElement element, VisualElement stopAtRoot)
        {
            VisualElement? current = element.parent;
            while (current != null && current != stopAtRoot)
            {
                if (IsLeafBuiltInControl(current))
                    return true;
                current = current.parent;
            }

            return false;
        }

        public static bool IsLeafBuiltInControl(VisualElement element)
        {
            return element is Slider
                || element is SliderInt
                || element is MinMaxSlider
                || element is Scroller
                || element is Toggle
                || element is RadioButton
                || element is TextInputBaseField<string>
                || element is PopupField<string>
                || element is DropdownField;
        }

        public static T? FindAncestor<T>(VisualElement element)
            where T : VisualElement
        {
            VisualElement? current = element.parent;
            while (current != null)
            {
                if (current is T match)
                    return match;
                current = current.parent;
            }

            return null;
        }

        public static string BuildElementPath(VisualElement element, VisualElement root)
        {
            var segments = new Stack<string>();
            VisualElement? current = element;
            while (current != null)
            {
                segments.Push(FormatSegment(current));
                if (current == root)
                    break;
                current = current.parent;
            }

            var sb = new StringBuilder();
            while (segments.Count > 0)
            {
                if (sb.Length > 0)
                    sb.Append('/');
                sb.Append(segments.Pop());
            }

            return sb.ToString();
        }

        private static string FormatSegment(VisualElement element)
        {
            string typeName = element.GetType().Name;
            if (!string.IsNullOrEmpty(element.name))
                return $"{typeName}#{element.name}";

            foreach (string cls in element.GetClasses())
            {
                if (!cls.StartsWith("unity-", StringComparison.Ordinal))
                    return $"{typeName}.{cls}";
            }

            return typeName;
        }
    }
}
