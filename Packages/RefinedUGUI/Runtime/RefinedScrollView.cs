using System;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI
{
    public enum ScrollMovementType
    {
        Elastic,
        Clamped,
    }

    public class RefinedScrollView : Pressable, IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler
    {
        private const float WheelScrollStep = 40f;

        private const float AxisScrollStepFraction = 0.1f;

        private const float RubberBandFactor = 0.55f;

        private const float VelocitySmoothingRate = 10f;

        private const float InertiaStopSpeed = 1f;

        private const float ElasticSettleDistance = 0.1f;

        [SerializeField]
        private RectTransform _viewport;

        [SerializeField]
        private RectTransform _content;

        [SerializeField]
        private bool _horizontal = true;

        [SerializeField]
        private bool _vertical = true;

        [SerializeField]
        private ScrollMovementType _movementType = ScrollMovementType.Elastic;

        [SerializeField]
        private bool _inertia = true;

        [SerializeField]
        private float _decelerationRate = 0.135f;

        [SerializeField]
        private float _elasticity = 0.1f;

        [SerializeField]
        private float _scrollSensitivity = 1f;

        [SerializeField]
        private RefinedScrollbar _horizontalScrollbar;

        [SerializeField]
        private RefinedScrollbar _verticalScrollbar;

        private Vector2 _scrollOffset;

        private Vector2 _velocity;

        private Vector2 _homePosition;

        private Vector2 _lastStepOffset;

        private Vector2 _lastContentSize;

        private Vector2 _lastViewSize;

        private Vector2 _notifiedPosition;

        private bool _isDragging;

        private bool _endedByPointerUp;

        private readonly ReactiveProperty<Vector2> _normalizedPositionState = new(new Vector2(0f, 1f));

        private IDisposable _horizontalScrollbarSubscription;

        private IDisposable _verticalScrollbarSubscription;

        public ReadOnlyReactiveProperty<Vector2> NormalizedPosition => _normalizedPositionState;

        public RectTransform Viewport
        {
            get => _viewport;
            set
            {
                _viewport = value;
                ApplyScroll();
            }
        }

        public RectTransform Content
        {
            get => _content;
            set
            {
                _content = value;

                if (_content != null)
                {
                    _homePosition = _content.anchoredPosition;
                }

                ApplyScroll();
            }
        }

        public bool Horizontal
        {
            get => _horizontal;
            set
            {
                if (_horizontal == value)
                    return;

                _horizontal = value;

                if (!_horizontal)
                {
                    _scrollOffset.x = 0f;
                }

                ApplyScroll();
            }
        }

        public bool Vertical
        {
            get => _vertical;
            set
            {
                if (_vertical == value)
                    return;

                _vertical = value;

                if (!_vertical)
                {
                    _scrollOffset.y = 0f;
                }

                ApplyScroll();
            }
        }

        public ScrollMovementType MovementType
        {
            get => _movementType;
            set
            {
                _movementType = value;

                if (_movementType == ScrollMovementType.Clamped)
                {
                    _scrollOffset = ClampOffset(_scrollOffset);
                }

                ApplyScroll();
            }
        }

        public bool Inertia
        {
            get => _inertia;
            set => _inertia = value;
        }

        public float DecelerationRate
        {
            get => _decelerationRate;
            set => _decelerationRate = Mathf.Clamp01(value);
        }

        public float Elasticity
        {
            get => _elasticity;
            set => _elasticity = value;
        }

        public float ScrollSensitivity
        {
            get => _scrollSensitivity;
            set => _scrollSensitivity = value;
        }

        public RefinedScrollbar HorizontalScrollbar
        {
            get => _horizontalScrollbar;
            set
            {
                if (_horizontalScrollbar == value)
                    return;

                if (_horizontalScrollbar != null)
                {
                    _horizontalScrollbarSubscription?.Dispose();
                    _horizontalScrollbarSubscription = null;
                }

                _horizontalScrollbar = value;

                if (_horizontalScrollbar != null)
                {
                    _horizontalScrollbarSubscription = _horizontalScrollbar.Value.Skip(1).Subscribe(OnHorizontalScrollbarValueChanged);
                }

                ApplyScroll();
            }
        }

        public RefinedScrollbar VerticalScrollbar
        {
            get => _verticalScrollbar;
            set
            {
                if (_verticalScrollbar == value)
                    return;

                if (_verticalScrollbar != null)
                {
                    _verticalScrollbarSubscription?.Dispose();
                    _verticalScrollbarSubscription = null;
                }

                _verticalScrollbar = value;

                if (_verticalScrollbar != null)
                {
                    _verticalScrollbarSubscription = _verticalScrollbar.Value.Skip(1).Subscribe(OnVerticalScrollbarValueChanged);
                }

                ApplyScroll();
            }
        }

        private Vector2 ComputedNormalizedPosition
        {
            get
            {
                var max = MaxOffset;
                return new Vector2(max.x > 0f ? Mathf.Clamp01(_scrollOffset.x / max.x) : 0f, max.y > 0f ? 1f - Mathf.Clamp01(_scrollOffset.y / max.y) : 1f);
            }
            set
            {
                StopMovement();

                var max = MaxOffset;
                var clamped = new Vector2(Mathf.Clamp01(value.x), Mathf.Clamp01(value.y));
                _scrollOffset = new Vector2(clamped.x * max.x, (1f - clamped.y) * max.y);
                ApplyScroll();
            }
        }

        public void SetNormalizedPosition(Vector2 value) => ComputedNormalizedPosition = value;

        public Vector2 Velocity => _velocity;

        public void StopMovement()
        {
            _velocity = Vector2.zero;
        }

        protected virtual void OnScrollPositionChanged(Vector2 normalizedPosition)
        {
            _normalizedPositionState.Value = normalizedPosition;
        }

        protected override void Awake()
        {
            base.Awake();

            if (_content != null)
            {
                _homePosition = _content.anchoredPosition;
            }

            if (_horizontalScrollbar != null)
            {
                _horizontalScrollbarSubscription = _horizontalScrollbar.Value.Skip(1).Subscribe(OnHorizontalScrollbarValueChanged);
            }

            if (_verticalScrollbar != null)
            {
                _verticalScrollbarSubscription = _verticalScrollbar.Value.Skip(1).Subscribe(OnVerticalScrollbarValueChanged);
            }

            _lastStepOffset = _scrollOffset;
            ApplyScroll();
        }

        protected override void OnValidate()
        {
            base.OnValidate();

            if (_movementType == ScrollMovementType.Clamped)
            {
                _scrollOffset = ClampOffset(_scrollOffset);
            }

            ApplyScroll();
        }

        protected override void OnDestroy()
        {
            _horizontalScrollbarSubscription?.Dispose();
            _horizontalScrollbarSubscription = null;
            _verticalScrollbarSubscription?.Dispose();
            _verticalScrollbarSubscription = null;
            _normalizedPositionState.Dispose();
            base.OnDestroy();
        }

#pragma warning disable UNT0021 // Unity メッセージは private でも呼ばれ、protected 化は継承面の公開 API を広げ、派生側の同名メッセージと衝突し得るため private のままにする
        private void LateUpdate()
        {
            if (_isDragging || _velocity != Vector2.zero || IsOutOfBounds() || _lastContentSize != ContentSize || _lastViewSize != ViewSize)
            {
                StepMovement(Time.unscaledDeltaTime);
            }
        }
#pragma warning restore UNT0021

        protected override void OnPointerDown(PointerEventData eventData)
        {
            _endedByPointerUp = false;
            base.OnPointerDown(eventData);
        }

        protected override void OnPointerUp(PointerEventData eventData)
        {
            _endedByPointerUp = true;
            base.OnPointerUp(eventData);
        }

        protected override void OnReleased(PointerEventData eventData)
        {
            base.OnReleased(eventData);

            if (_isDragging && !_endedByPointerUp)
            {
                _isDragging = false;
                _velocity = Vector2.zero;
            }
        }

        void IBeginDragHandler.OnBeginDrag(PointerEventData eventData)
        {
            if (!AcceptsInput)
                return;

            _isDragging = true;
            _velocity = Vector2.zero;
            _lastStepOffset = _scrollOffset;
        }

        void IDragHandler.OnDrag(PointerEventData eventData)
        {
            if (!AcceptsInput || !_isDragging)
                return;

            if (!TryGetLocalDelta(eventData, out var localDelta))
                return;

            var remainder = ConsumeOffsetDelta(new Vector2(-localDelta.x, localDelta.y));
            if (remainder != Vector2.zero)
            {
                ForwardToParent(remainder);
            }
        }

        void IEndDragHandler.OnEndDrag(PointerEventData eventData)
        {
            if (!_endedByPointerUp || !_inertia)
            {
                _velocity = Vector2.zero;
            }

            _isDragging = false;
            _endedByPointerUp = false;
        }

        void IScrollHandler.OnScroll(PointerEventData eventData)
        {
            if (!AcceptsInput)
                return;

            StopMovement();

            var desired = new Vector2(eventData.scrollDelta.x, -eventData.scrollDelta.y) * (WheelScrollStep * _scrollSensitivity);
            var remainder = ConsumeOffsetDelta(desired);
            if (remainder != Vector2.zero)
            {
                ForwardToParent(remainder);
            }
        }

        protected override void OnMove(AxisEventData eventData)
        {
            var axis = -1;
            var sign = 0f;

            switch (eventData.moveDir)
            {
                case MoveDirection.Left:
                    axis = 0;
                    sign = -1f;
                    break;
                case MoveDirection.Right:
                    axis = 0;
                    sign = 1f;
                    break;
                case MoveDirection.Up:
                    axis = 1;
                    sign = -1f;
                    break;
                case MoveDirection.Down:
                    axis = 1;
                    sign = 1f;
                    break;
            }

            if (axis < 0 || !CanScroll(axis))
            {
                base.OnMove(eventData);
                return;
            }

            StopMovement();

            var delta = Vector2.zero;
            delta[axis] = sign * AxisScrollStepFraction * MaxOffset[axis];
            ConsumeOffsetDelta(delta);
        }

        internal void StepMovement(float deltaTime)
        {
            if (deltaTime <= 0f)
                return;

            if (_isDragging)
            {
                var instant = (_scrollOffset - _lastStepOffset) / deltaTime;
                _velocity = Vector2.Lerp(_velocity, instant, Mathf.Clamp01(deltaTime * VelocitySmoothingRate));
                _lastStepOffset = _scrollOffset;
                return;
            }

            var max = MaxOffset;
            var changed = false;

            for (var axis = 0; axis < 2; axis++)
            {
                var offset = _scrollOffset[axis];
                var bound = max[axis];

                if (offset < 0f || offset > bound)
                {
                    if (_movementType == ScrollMovementType.Elastic)
                    {
                        var target = Mathf.Clamp(offset, 0f, bound);
                        var velocity = _velocity[axis];
                        var next = Mathf.SmoothDamp(offset, target, ref velocity, _elasticity, Mathf.Infinity, deltaTime);

                        if (Mathf.Abs(next - target) <= ElasticSettleDistance && Mathf.Abs(velocity) <= InertiaStopSpeed)
                        {
                            next = target;
                            velocity = 0f;
                        }

                        _velocity[axis] = velocity;
                        _scrollOffset[axis] = next;
                    }
                    else
                    {
                        _scrollOffset[axis] = Mathf.Clamp(offset, 0f, bound);
                        _velocity[axis] = 0f;
                    }

                    changed = true;
                }
                else if (_velocity[axis] != 0f)
                {
                    var next = offset + _velocity[axis] * deltaTime;
                    var velocity = _velocity[axis] * Mathf.Pow(_decelerationRate, deltaTime);

                    if (_movementType == ScrollMovementType.Clamped)
                    {
                        var clamped = Mathf.Clamp(next, 0f, bound);

                        if (clamped != next)
                        {
                            next = clamped;
                            velocity = 0f;
                        }
                    }

                    if (Mathf.Abs(velocity) < InertiaStopSpeed)
                    {
                        velocity = 0f;
                    }

                    _velocity[axis] = velocity;
                    _scrollOffset[axis] = next;
                    changed = true;
                }
            }

            if (changed || _lastContentSize != ContentSize || _lastViewSize != ViewSize)
            {
                ApplyScroll();
            }
        }

        internal void ConsumeForwardedDrag(Vector2 delta)
        {
            StopMovement();

            var remainder = ConsumeOffsetDelta(delta);
            if (remainder != Vector2.zero)
            {
                ForwardToParent(remainder);
            }
        }

        private Vector2 ViewSize => _viewport != null ? _viewport.rect.size : Vector2.zero;

        private Vector2 ContentSize => _content != null ? _content.rect.size : Vector2.zero;

        private Vector2 MaxOffset
        {
            get
            {
                var content = ContentSize;
                var view = ViewSize;
                return new Vector2(Mathf.Max(0f, content.x - view.x), Mathf.Max(0f, content.y - view.y));
            }
        }

        private bool CanScroll(int axis)
        {
            return (axis == 0 ? _horizontal : _vertical) && MaxOffset[axis] > 0f;
        }

        private bool IsOutOfBounds()
        {
            var max = MaxOffset;
            return _scrollOffset.x < 0f || _scrollOffset.x > max.x || _scrollOffset.y < 0f || _scrollOffset.y > max.y;
        }

        private Vector2 ClampOffset(Vector2 offset)
        {
            var max = MaxOffset;
            return new Vector2(Mathf.Clamp(offset.x, 0f, max.x), Mathf.Clamp(offset.y, 0f, max.y));
        }

        private Vector2 ConsumeOffsetDelta(Vector2 delta)
        {
            var max = MaxOffset;
            var consumed = Vector2.zero;

            for (var axis = 0; axis < 2; axis++)
            {
                if (delta[axis] == 0f || !CanScroll(axis))
                    continue;

                var target = _scrollOffset[axis] + delta[axis];
                var applied = _movementType == ScrollMovementType.Clamped ? Mathf.Clamp(target, 0f, max[axis]) : target;
                consumed[axis] = applied - _scrollOffset[axis];
                _scrollOffset[axis] = applied;
            }

            if (consumed != Vector2.zero)
            {
                ApplyScroll();
            }

            return delta - consumed;
        }

        private void ForwardToParent(Vector2 remainder)
        {
            var parent = FindParentScrollView();

            if (parent != null && parent.AcceptsInput)
            {
                parent.ConsumeForwardedDrag(remainder);
            }
        }

        private RefinedScrollView FindParentScrollView()
        {
            var current = transform.parent;

            while (current != null)
            {
                if (current.TryGetComponent(out RefinedScrollView view))
                {
                    return view;
                }

                current = current.parent;
            }

            return null;
        }

        private bool TryGetLocalDelta(PointerEventData eventData, out Vector2 localDelta)
        {
            localDelta = Vector2.zero;

            if (_viewport == null)
                return false;

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewport, eventData.position, eventData.pressEventCamera, out var current))
                return false;

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewport, eventData.position - eventData.delta, eventData.pressEventCamera, out var previous))
                return false;

            localDelta = current - previous;
            return true;
        }

        private void ApplyScroll()
        {
            if (_content != null)
            {
                var display = DisplayOffset;
                _content.anchoredPosition = _homePosition + new Vector2(-display.x, display.y);
            }

            SyncScrollbars();
            NotifyIfChanged();

            _lastContentSize = ContentSize;
            _lastViewSize = ViewSize;
        }

        private Vector2 DisplayOffset
        {
            get
            {
                var max = MaxOffset;
                var view = ViewSize;
                return new Vector2(DisplayAxis(0, max.x, view.x), DisplayAxis(1, max.y, view.y));
            }
        }

        private float DisplayAxis(int axis, float max, float viewSize)
        {
            var offset = _scrollOffset[axis];

            if (_movementType != ScrollMovementType.Elastic)
            {
                return Mathf.Clamp(offset, 0f, max);
            }

            if (offset < 0f)
            {
                return RubberDelta(offset, viewSize);
            }

            if (offset > max)
            {
                return max + RubberDelta(offset - max, viewSize);
            }

            return offset;
        }

        private static float RubberDelta(float overStretching, float viewSize)
        {
            if (viewSize <= 0f)
            {
                return overStretching;
            }

            return (1f - 1f / (Mathf.Abs(overStretching) * RubberBandFactor / viewSize + 1f)) * viewSize * Mathf.Sign(overStretching);
        }

        private void SyncScrollbars()
        {
            var normalized = ComputedNormalizedPosition;
            var content = ContentSize;
            var view = ViewSize;

            if (_horizontalScrollbar != null)
            {
                _horizontalScrollbar.SyncValue(normalized.x);
                _horizontalScrollbar.Size = content.x > 0f ? Mathf.Clamp01(view.x / content.x) : 1f;
            }

            if (_verticalScrollbar != null)
            {
                _verticalScrollbar.SyncValue(normalized.y);
                _verticalScrollbar.Size = content.y > 0f ? Mathf.Clamp01(view.y / content.y) : 1f;
            }
        }

        private void NotifyIfChanged()
        {
            var normalized = ComputedNormalizedPosition;

            if (normalized == _notifiedPosition)
                return;

            _notifiedPosition = normalized;
            OnScrollPositionChanged(normalized);
        }

        private void OnHorizontalScrollbarValueChanged(float value)
        {
            var position = ComputedNormalizedPosition;
            position.x = value;
            ComputedNormalizedPosition = position;
        }

        private void OnVerticalScrollbarValueChanged(float value)
        {
            var position = ComputedNormalizedPosition;
            position.y = value;
            ComputedNormalizedPosition = position;
        }
    }
}
