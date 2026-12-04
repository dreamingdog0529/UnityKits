using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI
{
    public abstract class RefinedSelectable : UIBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler, ISelectHandler, IDeselectHandler, IMoveHandler, ICancelHandler, IGroupStateReceiver
    {
        private const int UnregisteredIndex = -1;

        [SerializeField]
        private bool _isInteractable = true;

        [SerializeField]
        private FocusNavigation _navigation;

        private GroupStateTracker _groupState = GroupStateTracker.Create();

        private readonly ReactiveProperty<bool> _isHovered = new(false);

        private readonly ReactiveProperty<bool> _isPressed = new(false);

        private readonly ReactiveProperty<bool> _isFocused = new(false);

        private readonly Subject<Unit> _cancelled = new();

        internal int _registryIndex = UnregisteredIndex;

        public bool IsInteractable
        {
            get => _isInteractable;
            set => SetInteractable(value);
        }

        public ReadOnlyReactiveProperty<bool> IsInteractableInHierarchy => _groupState.IsInteractableInHierarchy;

        public ReadOnlyReactiveProperty<bool> IsInputBlocked => _groupState.IsInputBlocked;

        public bool AcceptsInput => isActiveAndEnabled && IsInteractableInHierarchy.CurrentValue && !IsInputBlocked.CurrentValue;

        public ReadOnlyReactiveProperty<bool> IsHovered => _isHovered;

        public ReadOnlyReactiveProperty<bool> IsPressed => _isPressed;

        public ReadOnlyReactiveProperty<bool> IsFocused => _isFocused;

        public Observable<Unit> Cancelled => _cancelled;

        public FocusNavigation Navigation
        {
            get => _navigation;
            set => _navigation = value;
        }

        public void Select()
        {
            if (!AcceptsInput)
                return;

            var eventSystem = EventSystem.current;
            if (eventSystem == null || eventSystem.alreadySelecting)
                return;

            eventSystem.SetSelectedGameObject(gameObject);
        }

        public RefinedSelectable? FindNavigationTarget(MoveDirection direction)
        {
            return _navigation.Mode switch
            {
                FocusNavigationMode.None => null,
                FocusNavigationMode.Explicit => GetValidExplicitTarget(direction),
                _ => FocusNavigationSearch.FindAutomatic(FocusNavigationRegistry.ActiveSelectables, this, direction),
            };
        }

        protected virtual void OnInteractionStateChanged(bool isInteractable)
        {
            if (!isInteractable)
            {
                CancelPress();
                ReleaseFocus();
            }
        }

        protected virtual void OnInputBlockedChanged(bool isInputBlocked)
        {
            if (!isInputBlocked)
                return;

            CancelPress();
            ReleaseFocus();
            ClearHover();
        }

        protected virtual void OnPointerDown(PointerEventData eventData)
        {
            if (!_isPressed.Value)
            {
                _isPressed.Value = true;
            }
        }

        protected virtual void OnPointerUp(PointerEventData eventData)
        {
            if (_isPressed.Value)
            {
                _isPressed.Value = false;
            }
        }

        protected virtual void OnMove(AxisEventData eventData)
        {
            var target = FindNavigationTarget(eventData.moveDir);
            if (target != null && EventSystem.current is { } eventSystem)
            {
                eventSystem.SetSelectedGameObject(target.gameObject);
            }
        }

        protected override void Awake()
        {
            base.Awake();
            RefreshHierarchyState();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            RefreshHierarchyState();
            FocusNavigationRegistry.Register(this);
        }

        protected override void OnDisable()
        {
            FocusNavigationRegistry.Unregister(this);
            CancelPress();
            ReleaseFocus();
            ClearHover();
            base.OnDisable();
        }

        protected override void OnTransformParentChanged()
        {
            base.OnTransformParentChanged();
            RefreshHierarchyState();
        }

        protected override void OnCanvasGroupChanged()
        {
            base.OnCanvasGroupChanged();
            RefreshHierarchyState();
        }

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            base.OnValidate();
            _groupState.ApplyLocalInteractable(_isInteractable);
            OnInteractionStateChanged(IsInteractableInHierarchy.CurrentValue);
        }
#endif

        protected override void OnDestroy()
        {
            FocusNavigationRegistry.Unregister(this);
            _cancelled.OnCompleted();
            _cancelled.Dispose();
            _isHovered.Dispose();
            _isPressed.Dispose();
            _isFocused.Dispose();
            _groupState.Dispose();
            base.OnDestroy();
        }

        internal void RefreshHierarchyState()
        {
            _groupState.Refresh(transform, _isInteractable, out var interactableChanged, out var inputBlockedChanged);

            if (interactableChanged)
            {
                OnInteractionStateChanged(IsInteractableInHierarchy.CurrentValue);
            }

            if (inputBlockedChanged)
            {
                OnInputBlockedChanged(IsInputBlocked.CurrentValue);
            }
        }

        void IGroupStateReceiver.RefreshHierarchyState()
        {
            RefreshHierarchyState();
        }

        void IPointerEnterHandler.OnPointerEnter(PointerEventData eventData)
        {
            if (!AcceptsInput)
                return;

            if (!_isHovered.Value)
            {
                _isHovered.Value = true;
            }
        }

        void IPointerExitHandler.OnPointerExit(PointerEventData eventData)
        {
            CancelPress();
            ClearHover();
        }

        void IPointerDownHandler.OnPointerDown(PointerEventData eventData)
        {
            if (!AcceptsInput)
                return;

            OnPointerDown(eventData);
        }

        void IPointerUpHandler.OnPointerUp(PointerEventData eventData)
        {
            if (!AcceptsInput)
                return;

            OnPointerUp(eventData);
        }

        void ISelectHandler.OnSelect(BaseEventData eventData)
        {
            if (!AcceptsInput)
            {
                ReleaseFocus();
                return;
            }

            if (!_isFocused.Value)
            {
                _isFocused.Value = true;
            }
        }

        void IDeselectHandler.OnDeselect(BaseEventData eventData)
        {
            if (_isFocused.Value)
            {
                _isFocused.Value = false;
            }
        }

        void IMoveHandler.OnMove(AxisEventData eventData)
        {
            if (!AcceptsInput)
                return;

            OnMove(eventData);
        }

        void ICancelHandler.OnCancel(BaseEventData eventData)
        {
            if (!AcceptsInput)
                return;

            _cancelled.OnNext(Unit.Default);
        }

        private void SetInteractable(bool interactable)
        {
            if (_isInteractable == interactable)
                return;

            _isInteractable = interactable;
            if (_groupState.ApplyLocalInteractable(_isInteractable))
            {
                OnInteractionStateChanged(IsInteractableInHierarchy.CurrentValue);
            }
        }

        private RefinedSelectable? GetValidExplicitTarget(MoveDirection direction)
        {
            var explicitTarget = _navigation.GetExplicit(direction);
            return explicitTarget != null && explicitTarget.AcceptsInput ? explicitTarget : null;
        }

        private void CancelPress()
        {
            if (_isPressed.Value)
            {
                _isPressed.Value = false;
            }
        }

        private void ClearHover()
        {
            if (_isHovered.Value)
            {
                _isHovered.Value = false;
            }
        }

        private void ReleaseFocus()
        {
            if (EventSystem.current is { } eventSystem && eventSystem.currentSelectedGameObject == gameObject)
            {
                eventSystem.SetSelectedGameObject(null);
            }

            if (_isFocused.Value)
            {
                _isFocused.Value = false;
            }
        }
    }
}
