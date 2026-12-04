using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI
{
    public class RefinedScrollbar : RefinedSelectable, IDragHandler
    {
        private const float DefaultSize = 0.2f;

        private const float AxisStepFraction = 0.1f;

        private const float HalfFactor = 0.5f;

        [SerializeField]
        private RectTransform? _handleRect;

        [SerializeField]
        private AxisDirection _direction = AxisDirection.LeftToRight;

        [SerializeField]
        private float _size = DefaultSize;

        [SerializeField]
        private float _value;

        private float _dragOffset;

        private bool _isDragging;

        private readonly ReactiveProperty<float> _valueState = new(0f);

        public ReadOnlyReactiveProperty<float> Value => _valueState;

        public float Size
        {
            get => _size;
            set
            {
                _size = Mathf.Clamp01(value);
                UpdateVisuals();
            }
        }

        public RectTransform? HandleRect
        {
            get => _handleRect;
            set
            {
                _handleRect = value;
                UpdateVisuals();
            }
        }

        public AxisDirection Direction
        {
            get => _direction;
            set
            {
                _direction = value;
                UpdateVisuals();
            }
        }

        public void SetValue(float value) => ApplyValue(value);

        internal void Sync(float value, float size)
        {
            var clampedValue = Mathf.Clamp01(value);
            var clampedSize = Mathf.Clamp01(size);
            var visualChanged = !Mathf.Approximately(_value, clampedValue) || !Mathf.Approximately(_size, clampedSize);

            _value = clampedValue;
            _size = clampedSize;
            _valueState.Value = _value;

            if (visualChanged)
            {
                UpdateVisuals();
            }
        }

        protected override void Awake()
        {
            base.Awake();
            _value = Mathf.Clamp01(_value);
            _valueState.Value = _value;
            _size = Mathf.Clamp01(_size);
            UpdateVisuals();
        }

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            base.OnValidate();
            _value = Mathf.Clamp01(_value);
            _size = Mathf.Clamp01(_size);
            UpdateVisuals();
        }
#endif

        protected override void OnDisable()
        {
            _isDragging = false;
            base.OnDisable();
        }

        protected override void OnDestroy()
        {
            _valueState.Dispose();
            base.OnDestroy();
        }

        protected override void OnInteractionStateChanged(bool isInteractable)
        {
            if (!isInteractable)
            {
                _isDragging = false;
            }

            base.OnInteractionStateChanged(isInteractable);
        }

        protected override void OnInputBlockedChanged(bool isInputBlocked)
        {
            if (isInputBlocked)
            {
                _isDragging = false;
            }

            base.OnInputBlockedChanged(isInputBlocked);
        }

        protected override void OnPointerDown(PointerEventData eventData)
        {
            base.OnPointerDown(eventData);

            _isDragging = true;
            _dragOffset = 0f;

            var container = AxisDragUtility.ResolveDragContainer(transform, _handleRect);
            if (!AxisDragUtility.TryGetLocalPoint(container, eventData, out var localPoint))
                return;

            if (_handleRect != null && container != null)
            {
                var axis = AxisDragUtility.GetAxis(_direction);
                var handleCenter = GetHandleCenter(container, axis);
                _dragOffset = AxisDragUtility.CalculateHandleDragOffset(_handleRect, localPoint[axis], handleCenter, axis);
            }

            SetValueFromLocalPoint(container, localPoint);
        }

        protected override void OnPointerUp(PointerEventData eventData)
        {
            _isDragging = false;
            base.OnPointerUp(eventData);
        }

        void IDragHandler.OnDrag(PointerEventData eventData)
        {
            if (!AcceptsInput || !_isDragging)
                return;

            var container = AxisDragUtility.ResolveDragContainer(transform, _handleRect);
            if (AxisDragUtility.TryGetLocalPoint(container, eventData, out var localPoint))
            {
                SetValueFromLocalPoint(container, localPoint);
            }
        }

        protected override void OnMove(AxisEventData eventData)
        {
            var sign = AxisDragUtility.GetMoveSign(_direction, eventData.moveDir);
            if (sign == 0f)
            {
                base.OnMove(eventData);
                return;
            }

            ApplyValue(_value + sign * AxisStepFraction);
        }

        private void ApplyValue(float value)
        {
            var clamped = Mathf.Clamp01(value);
            if (_value == clamped)
                return;

            _value = clamped;
            UpdateVisuals();
            _valueState.Value = _value;
        }

        private void UpdateVisuals()
        {
            if (_handleRect == null)
                return;

            var axis = AxisDragUtility.GetAxis(_direction);
            var reversed = AxisDragUtility.IsReversed(_direction);
            var start = _value * (1f - _size);
            var spanMin = reversed ? 1f - start - _size : start;
            var spanMax = reversed ? 1f - start : start + _size;

            var anchorMin = _handleRect.anchorMin;
            var anchorMax = _handleRect.anchorMax;
            var offsetMin = _handleRect.offsetMin;
            var offsetMax = _handleRect.offsetMax;

            anchorMin[axis] = spanMin;
            anchorMax[axis] = spanMax;
            offsetMin[axis] = 0f;
            offsetMax[axis] = 0f;

            _handleRect.anchorMin = anchorMin;
            _handleRect.anchorMax = anchorMax;
            _handleRect.offsetMin = offsetMin;
            _handleRect.offsetMax = offsetMax;
        }

        private float GetHandleCenter(RectTransform container, int axis)
        {
            AxisDragUtility.GetAxisBounds(container.rect, axis, out var min, out var size);
            var reversed = AxisDragUtility.IsReversed(_direction);
            var start = _value * (1f - _size);
            var centerFraction = reversed ? 1f - start - _size * HalfFactor : start + _size * HalfFactor;
            return min + centerFraction * size;
        }

        private void SetValueFromLocalPoint(RectTransform? container, Vector2 localPoint)
        {
            var range = 1f - _size;
            if (range <= 0f)
                return;

            var axis = AxisDragUtility.GetAxis(_direction);
            if (!AxisDragUtility.TryGetFraction(container, axis, localPoint[axis], _dragOffset, out var centerFraction))
                return;

            var reversed = AxisDragUtility.IsReversed(_direction);
            var start = reversed ? 1f - centerFraction - _size * HalfFactor : centerFraction - _size * HalfFactor;
            ApplyValue(start / range);
        }
    }
}
