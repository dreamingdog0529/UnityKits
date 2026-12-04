using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI
{
    public class RefinedSlider : RefinedSelectable, IDragHandler
    {
        private const float DefaultMaxValue = 1f;

        private const float AxisStepFraction = 0.1f;

        private const float WholeNumberStep = 1f;

        [SerializeField]
        private RectTransform? _fillRect;

        [SerializeField]
        private RectTransform? _handleRect;

        [SerializeField]
        private AxisDirection _direction = AxisDirection.LeftToRight;

        [SerializeField]
        private float _minValue;

        [SerializeField]
        private float _maxValue = DefaultMaxValue;

        [SerializeField]
        private bool _wholeNumbers;

        [SerializeField]
        private float _value;

        private float _dragOffset;

        private bool _isDragging;

        private readonly ReactiveProperty<float> _valueState = new(0f);

        public ReadOnlyReactiveProperty<float> Value => _valueState;

        public float NormalizedValue
        {
            get
            {
                if (_maxValue <= _minValue)
                    return 0f;

                return Mathf.Clamp01((_value - _minValue) / (_maxValue - _minValue));
            }
        }

        public float MinValue
        {
            get => _minValue;
            set
            {
                _minValue = value;
                if (_maxValue < _minValue)
                {
                    _maxValue = _minValue;
                }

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
                if (_minValue > _maxValue)
                {
                    _minValue = _maxValue;
                }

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

        public RectTransform? FillRect
        {
            get => _fillRect;
            set
            {
                _fillRect = value;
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

        public void SetNormalizedValue(float value) => ApplyValue(_minValue + Mathf.Clamp01(value) * (_maxValue - _minValue));

        protected override void Awake()
        {
            base.Awake();
            NormalizeRange();
            _value = ClampValue(_value);
            _valueState.Value = _value;
            UpdateVisuals();
        }

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            base.OnValidate();
            NormalizeRange();
            _value = ClampValue(_value);
            _valueState.Value = _value;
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

            var step = _wholeNumbers ? WholeNumberStep : (_maxValue - _minValue) * AxisStepFraction;
            ApplyValue(_value + sign * step);
        }

        private void NormalizeRange()
        {
            if (_maxValue < _minValue)
            {
                _maxValue = _minValue;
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
            _valueState.Value = _value;
        }

        private void UpdateVisuals()
        {
            var axis = AxisDragUtility.GetAxis(_direction);
            var reversed = AxisDragUtility.IsReversed(_direction);
            var visualValue = reversed ? 1f - NormalizedValue : NormalizedValue;

            if (_fillRect != null)
            {
                var anchorMin = _fillRect.anchorMin;
                var anchorMax = _fillRect.anchorMax;
                var offsetMin = _fillRect.offsetMin;
                var offsetMax = _fillRect.offsetMax;

                anchorMin[axis] = reversed ? visualValue : 0f;
                anchorMax[axis] = reversed ? 1f : visualValue;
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

        private float GetHandleCenter(RectTransform container, int axis)
        {
            AxisDragUtility.GetAxisBounds(container.rect, axis, out var min, out var size);
            var reversed = AxisDragUtility.IsReversed(_direction);
            var visualValue = reversed ? 1f - NormalizedValue : NormalizedValue;
            return min + visualValue * size;
        }

        private void SetValueFromLocalPoint(RectTransform? container, Vector2 localPoint)
        {
            var axis = AxisDragUtility.GetAxis(_direction);
            if (!AxisDragUtility.TryGetFraction(container, axis, localPoint[axis], _dragOffset, out var fraction))
                return;

            var reversed = AxisDragUtility.IsReversed(_direction);
            SetNormalizedValue(reversed ? 1f - fraction : fraction);
        }
    }
}
