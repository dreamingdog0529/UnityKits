using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.UI
{
    public sealed class NestedScrollManipulator : Manipulator
    {
        private const float EdgeEpsilon = 0.01f;

        protected override void RegisterCallbacksOnTarget()
        {
            target.RegisterCallback<WheelEvent>(OnWheel, TrickleDown.TrickleDown);
        }

        protected override void UnregisterCallbacksFromTarget()
        {
            target.UnregisterCallback<WheelEvent>(OnWheel, TrickleDown.TrickleDown);
        }

        private void OnWheel(WheelEvent evt)
        {
            if (target is not ScrollView childScroll)
                return;

            var parentScroll = FindParentScrollView(childScroll);
            if (parentScroll is null)
                return;

            var deltaY = evt.delta.y;
            if (Mathf.Approximately(deltaY, 0f))
                return;

            var scroller = childScroll.verticalScroller;
            var atTop = scroller.value <= scroller.lowValue + EdgeEpsilon;
            var atBottom = scroller.value >= scroller.highValue - EdgeEpsilon;
            var cannotScrollFurther = (deltaY < 0f && atTop) || (deltaY > 0f && atBottom);
            if (!cannotScrollFurther)
                return;

            var nextOffset = parentScroll.scrollOffset;
            nextOffset.y = Mathf.Clamp(nextOffset.y + deltaY * parentScroll.mouseWheelScrollSize, parentScroll.verticalScroller.lowValue, parentScroll.verticalScroller.highValue);
            parentScroll.scrollOffset = nextOffset;
            evt.StopImmediatePropagation();
        }

        private static ScrollView? FindParentScrollView(VisualElement element)
        {
            var current = element.parent;
            while (current is not null)
            {
                if (current is ScrollView scrollView)
                    return scrollView;

                current = current.parent;
            }

            return null;
        }
    }
}
