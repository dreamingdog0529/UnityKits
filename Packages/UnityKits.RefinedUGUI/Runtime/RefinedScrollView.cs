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

    public class RefinedScrollView : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler, IGroupStateReceiver
    {
        private const float WheelScrollStep = 40f;

        private const float DefaultDecelerationRate = 0.135f;

        private const float DefaultElasticity = 0.1f;

        private const float DefaultScrollSensitivity = 1f;

        private const float FullScrollbarSize = 1f;

        [SerializeField]
        private bool _isInteractable = true;

        [SerializeField]
        private RectTransform? _viewport;

        [SerializeField]
        private RectTransform? _content;

        [SerializeField]
        private bool _horizontal = true;

        [SerializeField]
        private bool _vertical = true;

        [SerializeField]
        private ScrollMovementType _movementType = ScrollMovementType.Elastic;

        [SerializeField]
        private bool _inertia = true;

        [SerializeField]
        private float _decelerationRate = DefaultDecelerationRate;

        [SerializeField]
        private float _elasticity = DefaultElasticity;

        [SerializeField]
        private float _scrollSensitivity = DefaultScrollSensitivity;

        [SerializeField]
        private RefinedScrollbar? _horizontalScrollbar;

        [SerializeField]
        private RefinedScrollbar? _verticalScrollbar;

        private GroupStateTracker _groupState = GroupStateTracker.Create();

        private ScrollPhysics _physics;

        private Vector2 _homePosition;

        private Vector2 _lastContentSize;

        private Vector2 _lastViewSize;

        private Vector2 _notifiedPosition = new(0f, 1f);

        private bool _isDragging;

        private bool _isSyncingScrollbars;

        private RefinedScrollView? _parentScrollView;

        private bool _parentResolved;

        private readonly ReactiveProperty<Vector2> _normalizedPositionState = new(new Vector2(0f, 1f));

        private IDisposable? _horizontalScrollbarSubscription;

        private IDisposable? _verticalScrollbarSubscription;

        public bool IsInteractable
        {
            get => _isInteractable;
            set => SetInteractable(value);
        }

        public ReadOnlyReactiveProperty<bool> IsInteractableInHierarchy => _groupState.IsInteractableInHierarchy;

        public ReadOnlyReactiveProperty<bool> IsInputBlocked => _groupState.IsInputBlocked;

        public bool AcceptsInput => isActiveAndEnabled && IsInteractableInHierarchy.CurrentValue && !IsInputBlocked.CurrentValue;

        public ReadOnlyReactiveProperty<Vector2> NormalizedPosition => _normalizedPositionState;

        public Vector2 Velocity => _physics.Velocity;

        public RectTransform? Viewport
        {
            get => _viewport;
            set
            {
                _viewport = value;
                ApplyScroll();
            }
        }

        public RectTransform? Content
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
                    _physics.ResetAxis(0);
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
                    _physics.ResetAxis(1);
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
                    _physics.ClampOffset(MaxOffset);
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

        public RefinedScrollbar? HorizontalScrollbar
        {
            get => _horizontalScrollbar;
            set
            {
                if (_horizontalScrollbar == value)
                    return;

                _horizontalScrollbarSubscription?.Dispose();
                _horizontalScrollbarSubscription = null;
                _horizontalScrollbar = value;

                if (_horizontalScrollbar != null)
                {
                    _horizontalScrollbarSubscription = _horizontalScrollbar.Value.Skip(1).Subscribe(OnHorizontalScrollbarValueChanged);
                }

                ApplyScroll();
            }
        }

        public RefinedScrollbar? VerticalScrollbar
        {
            get => _verticalScrollbar;
            set
            {
                if (_verticalScrollbar == value)
                    return;

                _verticalScrollbarSubscription?.Dispose();
                _verticalScrollbarSubscription = null;
                _verticalScrollbar = value;

                if (_verticalScrollbar != null)
                {
                    _verticalScrollbarSubscription = _verticalScrollbar.Value.Skip(1).Subscribe(OnVerticalScrollbarValueChanged);
                }

                ApplyScroll();
            }
        }

        public void SetNormalizedPosition(Vector2 value)
        {
            _physics.SetNormalizedPosition(value, MaxOffset);
            ApplyScroll();
        }

        public void StopMovement()
        {
            _physics.StopMovement();
        }

        protected virtual void Awake()
        {
            RefreshHierarchyState();
            ResolveParentScrollView();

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

            ApplyScroll();
        }

        protected virtual void OnEnable()
        {
            RefreshHierarchyState();
        }

        protected virtual void OnDisable()
        {
            CancelDrag();
        }

        protected virtual void OnTransformParentChanged()
        {
            RefreshHierarchyState();
            ResolveParentScrollView();
        }

        protected virtual void OnValidate()
        {
            _groupState.ApplyLocalInteractable(_isInteractable);
            if (_movementType == ScrollMovementType.Clamped)
            {
                _physics.ClampOffset(MaxOffset);
            }

            ApplyScroll();
        }

        protected virtual void OnDestroy()
        {
            _horizontalScrollbarSubscription?.Dispose();
            _horizontalScrollbarSubscription = null;
            _verticalScrollbarSubscription?.Dispose();
            _verticalScrollbarSubscription = null;
            _normalizedPositionState.Dispose();
            _groupState.Dispose();
        }

#pragma warning disable UNT0021 // Unity メッセージは private でも呼ばれ、protected 化は継承面の公開 API を広げ、派生側の同名メッセージと衝突し得るため private のままにする
        private void LateUpdate()
        {
            if (_isDragging || _physics.Velocity != Vector2.zero || _physics.IsOutOfBounds(MaxOffset) || _lastContentSize != ContentSize || _lastViewSize != ViewSize)
            {
                StepMovement(UnityEngine.Time.unscaledDeltaTime);
            }
        }
#pragma warning restore UNT0021

        internal void RefreshHierarchyState()
        {
            _groupState.Refresh(transform, _isInteractable, out var interactableChanged, out var inputBlockedChanged);

            if ((interactableChanged && !IsInteractableInHierarchy.CurrentValue) || (inputBlockedChanged && IsInputBlocked.CurrentValue))
            {
                CancelDrag();
            }
        }

        void IGroupStateReceiver.RefreshHierarchyState()
        {
            RefreshHierarchyState();
        }

        void IBeginDragHandler.OnBeginDrag(PointerEventData eventData)
        {
            if (!AcceptsInput)
                return;

            _isDragging = true;
            _physics.BeginDrag();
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
            if (!_isDragging)
                return;

            if (!_inertia)
            {
                _physics.StopMovement();
            }

            _isDragging = false;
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

        internal void StepMovement(float deltaTime)
        {
            var changed = _physics.Step(deltaTime, _isDragging, MaxOffset, _movementType, _decelerationRate, _elasticity);
            if (changed || (!_isDragging && (_lastContentSize != ContentSize || _lastViewSize != ViewSize)))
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

        private void SetInteractable(bool interactable)
        {
            if (_isInteractable == interactable)
                return;

            _isInteractable = interactable;
            if (_groupState.ApplyLocalInteractable(_isInteractable) && !IsInteractableInHierarchy.CurrentValue)
            {
                CancelDrag();
            }
        }

        private void CancelDrag()
        {
            if (!_isDragging)
                return;

            _isDragging = false;
            _physics.StopMovement();
        }

        private Vector2 ConsumeOffsetDelta(Vector2 delta)
        {
            var max = MaxOffset;
            var canScrollX = _horizontal && max.x > 0f;
            var canScrollY = _vertical && max.y > 0f;
            var remainder = _physics.ConsumeDelta(delta, max, canScrollX, canScrollY, _movementType, out var moved);

            if (moved)
            {
                ApplyScroll();
            }

            return remainder;
        }

        private void ForwardToParent(Vector2 remainder)
        {
            if (!_parentResolved)
            {
                ResolveParentScrollView();
            }

            if (_parentScrollView != null && _parentScrollView.AcceptsInput)
            {
                _parentScrollView.ConsumeForwardedDrag(remainder);
            }
        }

        private void ResolveParentScrollView()
        {
            _parentResolved = true;
            _parentScrollView = null;

            var current = transform.parent;
            while (current != null)
            {
                if (current.TryGetComponent(out RefinedScrollView view))
                {
                    _parentScrollView = view;
                    return;
                }

                current = current.parent;
            }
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
            var max = MaxOffset;
            var view = ViewSize;
            var content = ContentSize;

            if (_content != null)
            {
                var display = _physics.GetDisplayOffset(max, view, _movementType);
                _content.anchoredPosition = _homePosition + new Vector2(-display.x, display.y);
            }

            SyncScrollbars(max, content, view);
            NotifyIfChanged(max);

            _lastContentSize = content;
            _lastViewSize = view;
        }

        private void SyncScrollbars(Vector2 max, Vector2 content, Vector2 view)
        {
            var normalized = _physics.GetNormalizedPosition(max);
            _isSyncingScrollbars = true;
            try
            {
                if (_horizontalScrollbar != null)
                {
                    var size = content.x > 0f ? Mathf.Clamp01(view.x / content.x) : FullScrollbarSize;
                    _horizontalScrollbar.Sync(normalized.x, size);
                }

                if (_verticalScrollbar != null)
                {
                    var size = content.y > 0f ? Mathf.Clamp01(view.y / content.y) : FullScrollbarSize;
                    _verticalScrollbar.Sync(normalized.y, size);
                }
            }
            finally
            {
                _isSyncingScrollbars = false;
            }
        }

        private void NotifyIfChanged(Vector2 max)
        {
            var normalized = _physics.GetNormalizedPosition(max);
            if (normalized == _notifiedPosition)
                return;

            _notifiedPosition = normalized;
            _normalizedPositionState.Value = normalized;
        }

        private void OnHorizontalScrollbarValueChanged(float value)
        {
            if (_isSyncingScrollbars)
                return;

            var position = _physics.GetNormalizedPosition(MaxOffset);
            position.x = value;
            SetNormalizedPosition(position);
        }

        private void OnVerticalScrollbarValueChanged(float value)
        {
            if (_isSyncingScrollbars)
                return;

            var position = _physics.GetNormalizedPosition(MaxOffset);
            position.y = value;
            SetNormalizedPosition(position);
        }
    }
}
