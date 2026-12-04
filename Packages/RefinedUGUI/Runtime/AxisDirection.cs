using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI
{
    public enum AxisDirection
    {
        LeftToRight = 0,
        RightToLeft = 1,
        BottomToTop = 2,
        TopToBottom = 3,
    }

    internal static class AxisDragUtility
    {
        private const int HorizontalAxis = 0;

        private const int VerticalAxis = 1;

        private const float HalfFactor = 0.5f;

        private const float PositiveSign = 1f;

        private const float NegativeSign = -1f;

        private const float ZeroSign = 0f;

        public static int GetAxis(AxisDirection direction)
        {
            return direction is AxisDirection.LeftToRight or AxisDirection.RightToLeft ? HorizontalAxis : VerticalAxis;
        }

        public static bool IsReversed(AxisDirection direction)
        {
            return direction is AxisDirection.RightToLeft or AxisDirection.TopToBottom;
        }

        public static RectTransform? ResolveDragContainer(Transform owner, RectTransform? handleRect)
        {
            if (handleRect != null && handleRect.parent is RectTransform handleParent)
                return handleParent;

            return owner as RectTransform;
        }

        public static bool TryGetLocalPoint(RectTransform? container, PointerEventData eventData, out Vector2 localPoint)
        {
            localPoint = Vector2.zero;
            if (container == null)
                return false;

            return RectTransformUtility.ScreenPointToLocalPointInRectangle(container, eventData.position, eventData.pressEventCamera, out localPoint);
        }

        public static void GetAxisBounds(Rect rect, int axis, out float min, out float size)
        {
            if (axis == HorizontalAxis)
            {
                min = rect.xMin;
                size = rect.width;
            }
            else
            {
                min = rect.yMin;
                size = rect.height;
            }
        }

        public static float CalculateHandleDragOffset(RectTransform? handleRect, float localCoordinate, float handleCenter, int axis)
        {
            if (handleRect == null)
                return 0f;

            if (Mathf.Abs(localCoordinate - handleCenter) <= handleRect.rect.size[axis] * HalfFactor)
                return handleCenter - localCoordinate;

            return 0f;
        }

        public static bool TryGetFraction(RectTransform? container, int axis, float localCoordinate, float dragOffset, out float fraction)
        {
            fraction = 0f;
            if (container == null)
                return false;

            GetAxisBounds(container.rect, axis, out var min, out var size);
            if (size <= 0f)
                return false;

            fraction = Mathf.Clamp01((localCoordinate + dragOffset - min) / size);
            return true;
        }

        public static float GetMoveSign(AxisDirection direction, MoveDirection moveDirection)
        {
            var sign = ZeroSign;
            if (GetAxis(direction) == HorizontalAxis)
            {
                if (moveDirection == MoveDirection.Right)
                    sign = PositiveSign;
                else if (moveDirection == MoveDirection.Left)
                    sign = NegativeSign;
            }
            else
            {
                if (moveDirection == MoveDirection.Up)
                    sign = PositiveSign;
                else if (moveDirection == MoveDirection.Down)
                    sign = NegativeSign;
            }

            if (sign == ZeroSign)
                return ZeroSign;

            return IsReversed(direction) ? -sign : sign;
        }
    }
}
