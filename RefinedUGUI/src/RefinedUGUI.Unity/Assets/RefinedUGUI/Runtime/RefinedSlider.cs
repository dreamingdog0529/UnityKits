using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI
{
    public enum SliderDirection
    {
        LeftToRight,
        RightToLeft,
        BottomToTop,
        TopToBottom,
    }

    public class RefinedSlider : Pressable, IDragHandler
    {
        [SerializeField]
        private RectTransform _fillRect;

        [SerializeField]
        private RectTransform _handleRect;

        [SerializeField]
        private SliderDirection _direction = SliderDirection.LeftToRight;

        [SerializeField]
        private float _minValue;

        [SerializeField]
        private float _maxValue = 1f;

        [SerializeField]
        private bool _wholeNumbers;

        [SerializeField]
        private float _value;

        private float _dragOffset;

        private readonly ReactiveProperty<float> _valueState = new(0f);

        public ReadOnlyReactiveProperty<float> ValueState => _valueState;

        public RectTransform FillRect
        {
            get => _fillRect;
            set
            {
                _fillRect = value;
                UpdateVisuals();
            }
        }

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

        public float MinValue
        {
            get => _minValue;
            set
            {
                _minValue = value;
                ApplyValue(_value);
                UpdateVisuals();
            }
        }

        public float MaxValue
        {
            get => _maxValue;
            set
            {
                _maxValue = value;
                ApplyValue(_value);
                UpdateVisuals();
            }
        }

        public bool WholeNumbers
        {
            get => _wholeNumbers;
            set
            {
                _wholeNumbers = value;
                ApplyValue(_value);
                UpdateVisuals();
            }
        }

        public float Value
        {
            get => _value;
            set => ApplyValue(value);
        }

        public float NormalizedValue
        {
            get
            {
                if (_maxValue <= _minValue)
                    return 0f;

                return Mathf.Clamp01((_value - _minValue) / (_maxValue - _minValue));
            }
            set => ApplyValue(_minValue + Mathf.Clamp01(value) * (_maxValue - _minValue));
        }

        protected virtual void OnValueChanged(float value)
        {
            _valueState.Value = value;
        }

        protected override void Awake()
        {
            base.Awake();
            _valueState.Value = _value;
            UpdateVisuals();
        }

        protected override void OnValidate()
        {
            base.OnValidate();
            _value = ClampValue(_value);
            _valueState.Value = _value;
            UpdateVisuals();
        }

        protected override void OnDestroy()
        {
            _valueState.Dispose();
            base.OnDestroy();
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

        private float ClampValue(float value)
        {
            var clamped = Mathf.Clamp(value, _minValue, _maxValue);
            return _wholeNumbers ? Mathf.Round(clamped) : clamped;
        }

        private void ApplyValue(float value)
        {
            var clamped = ClampValue(value);
            if (_value == clamped)
                return;

            _value = clamped;
            UpdateVisuals();
            OnValueChanged(_value);
        }

        private void UpdateVisuals()
        {
            var axis = Axis;
            var visualValue = ReverseValue ? 1f - NormalizedValue : NormalizedValue;

            if (_fillRect != null)
            {
                var anchorMin = _fillRect.anchorMin;
                var anchorMax = _fillRect.anchorMax;
                var offsetMin = _fillRect.offsetMin;
                var offsetMax = _fillRect.offsetMax;

                anchorMin[axis] = ReverseValue ? visualValue : 0f;
                anchorMax[axis] = ReverseValue ? 1f : visualValue;
                offsetMin[axis] = 0f;
                offsetMax[axis] = 0f;

                _fillRect.anchorMin = anchorMin;
                _fillRect.anchorMax = anchorMax;
                _fillRect.offsetMin = offsetMin;
                _fillRect.offsetMax = offsetMax;
            }

            if (_handleRect != null)
            {
                var anchorMin = _handleRect.anchorMin;
                var anchorMax = _handleRect.anchorMax;

                anchorMin[axis] = visualValue;
                anchorMax[axis] = visualValue;

                _handleRect.anchorMin = anchorMin;
                _handleRect.anchorMax = anchorMax;
            }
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
            var visualValue = ReverseValue ? 1f - NormalizedValue : NormalizedValue;
            return min + visualValue * size;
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

            var min = axis == 0 ? rect.xMin : rect.yMin;
            var fraction = Mathf.Clamp01((localPoint[axis] + _dragOffset - min) / size);
            NormalizedValue = ReverseValue ? 1f - fraction : fraction;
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

            var step = _wholeNumbers ? 1f : (_maxValue - _minValue) * 0.1f;
            return sign * step;
        }
    }
}
