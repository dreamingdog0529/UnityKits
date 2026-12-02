using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI
{
    public class RefinedScrollbar : Pressable, IDragHandler
    {
        private const float AxisStepFraction = 0.1f;

        [SerializeField]
        private RectTransform _handleRect;

        [SerializeField]
        private SliderDirection _direction = SliderDirection.LeftToRight;

        [SerializeField]
        private float _size = 0.2f;

        [SerializeField]
        private float _value;

        private float _dragOffset;

        private readonly ReactiveProperty<float> _valueState = new(0f);

        public ReadOnlyReactiveProperty<float> ValueState => _valueState;

        public RectTransform HandleRect
        {
            get => _handleRect;
            set
            {
                _handleRect = value;
                UpdateVisuals();
            }
        }

        public SliderDirection Direction
        {
            get => _direction;
            set
            {
                _direction = value;
                UpdateVisuals();
            }
        }

        public float Size
        {
            get => _size;
            set
            {
                _size = Mathf.Clamp01(value);
                UpdateVisuals();
            }
        }

        public float Value
        {
            get => _value;
            set => ApplyValue(value);
        }

        protected virtual void OnValueChanged(float value)
        {
            _valueState.Value = value;
        }

        internal void SyncValue(float value)
        {
            _value = Mathf.Clamp01(value);
            UpdateVisuals();
        }

        protected override void Awake()
        {
            base.Awake();
            _value = Mathf.Clamp01(_value);
            _valueState.Value = _value;
            _size = Mathf.Clamp01(_size);
            UpdateVisuals();
        }

        protected override void OnDestroy()
        {
            _valueState.Dispose();
            base.OnDestroy();
        }

        protected override void OnValidate()
        {
            base.OnValidate();
            _value = Mathf.Clamp01(_value);
            _size = Mathf.Clamp01(_size);
            UpdateVisuals();
        }

        protected override void OnPointerDown(PointerEventData eventData)
        {
            base.OnPointerDown(eventData);

            _dragOffset = 0f;

            if (!TryGetLocalPoint(eventData, out var localPoint))
                return;

            if (_handleRect != null)
            {
                var axis = Axis;
                var handleCenter = GetHandleCenter(axis);

                if (Mathf.Abs(localPoint[axis] - handleCenter) <= _handleRect.rect.size[axis] * 0.5f)
                {
                    _dragOffset = handleCenter - localPoint[axis];
                }
            }

            SetValueFromLocalPoint(localPoint);
        }

        void IDragHandler.OnDrag(PointerEventData eventData)
        {
            if (!AcceptsInput || !IsPressing)
                return;

            if (TryGetLocalPoint(eventData, out var localPoint))
            {
                SetValueFromLocalPoint(localPoint);
            }
        }

        protected override void OnMove(AxisEventData eventData)
        {
            var delta = GetAxisDelta(eventData.moveDir);

            if (delta == 0f)
            {
                base.OnMove(eventData);
                return;
            }

            ApplyValue(_value + delta);
        }

        private int Axis => _direction is SliderDirection.LeftToRight or SliderDirection.RightToLeft ? 0 : 1;

        private bool ReverseValue => _direction is SliderDirection.RightToLeft or SliderDirection.TopToBottom;

        private RectTransform DragContainer
        {
            get
            {
                if (_handleRect != null && _handleRect.parent is RectTransform handleParent)
                    return handleParent;

                return transform as RectTransform;
            }
        }

        private void ApplyValue(float value)
        {
            var clamped = Mathf.Clamp01(value);

            if (_value == clamped)
                return;

            _value = clamped;
            UpdateVisuals();
            OnValueChanged(_value);
        }

        private void UpdateVisuals()
        {
            if (_handleRect == null)
                return;

            var axis = Axis;
            var start = _value * (1f - _size);
            var spanMin = ReverseValue ? 1f - start - _size : start;
            var spanMax = ReverseValue ? 1f - start : start + _size;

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

        private bool TryGetLocalPoint(PointerEventData eventData, out Vector2 localPoint)
        {
            localPoint = Vector2.zero;
            var container = DragContainer;

            if (container == null)
                return false;

            return RectTransformUtility.ScreenPointToLocalPointInRectangle(container, eventData.position, eventData.pressEventCamera, out localPoint);
        }

        private float GetHandleCenter(int axis)
        {
            var container = DragContainer;
            var rect = container.rect;
            var min = axis == 0 ? rect.xMin : rect.yMin;
            var size = axis == 0 ? rect.width : rect.height;
            var start = _value * (1f - _size);
            var centerFraction = ReverseValue ? 1f - start - _size * 0.5f : start + _size * 0.5f;
            return min + centerFraction * size;
        }

        private void SetValueFromLocalPoint(Vector2 localPoint)
        {
            var container = DragContainer;

            if (container == null)
                return;

            var axis = Axis;
            var rect = container.rect;
            var size = axis == 0 ? rect.width : rect.height;

            if (size <= 0f)
                return;

            var range = 1f - _size;

            if (range <= 0f)
                return;

            var min = axis == 0 ? rect.xMin : rect.yMin;
            var centerFraction = Mathf.Clamp01((localPoint[axis] + _dragOffset - min) / size);
            var start = ReverseValue ? 1f - centerFraction - _size * 0.5f : centerFraction - _size * 0.5f;
            ApplyValue(start / range);
        }

        private float GetAxisDelta(MoveDirection direction)
        {
            var sign = 0f;

            if (Axis == 0)
            {
                if (direction == MoveDirection.Right)
                    sign = 1f;
                else if (direction == MoveDirection.Left)
                    sign = -1f;
            }
            else
            {
                if (direction == MoveDirection.Up)
                    sign = 1f;
                else if (direction == MoveDirection.Down)
                    sign = -1f;
            }

            if (sign == 0f)
                return 0f;

            if (ReverseValue)
                sign = -sign;

            return sign * AxisStepFraction;
        }
    }
}
