using System;
using UnityEngine.UIElements;

namespace UnityKits.UI
{
    public static class UiVisualElementExtensions
    {
        public const string InputBlockedClassName = "uk-input-blocked";

        public static bool IsInputBlockedInHierarchy(this VisualElement element)
        {
            if (element is null)
                throw new ArgumentNullException(nameof(element));

            var current = element;
            while (current is not null)
            {
                if (current.ClassListContains(InputBlockedClassName))
                    return true;

                current = current.parent;
            }

            return false;
        }

        public static bool AcceptsInput(this VisualElement element)
        {
            if (element is null)
                throw new ArgumentNullException(nameof(element));

            if (!element.enabledInHierarchy)
                return false;

            if (IsHiddenInHierarchy(element))
                return false;

            return !element.IsInputBlockedInHierarchy();
        }

        public static void BlurDescendantFocus(this VisualElement root)
        {
            if (root is null)
                throw new ArgumentNullException(nameof(root));

            var focused = root.focusController?.focusedElement;
            if (focused is VisualElement focusedElement && (focusedElement == root || root.Contains(focusedElement)))
                focusedElement.Blur();
        }

        internal static bool IsHiddenInHierarchy(VisualElement element)
        {
            var current = element;
            while (current is not null)
            {
                if (
                    current.style.display == DisplayStyle.None
                    || (current.panel is not null && current.resolvedStyle.display == DisplayStyle.None)
                )
                    return true;

                current = current.parent;
            }

            return false;
        }
    }
}
