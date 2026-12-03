using System.Collections.Generic;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI
{
    public class Pressable : Interactable, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler, IMoveHandler, ISubmitHandler, ICancelHandler
    {
        private static readonly List<Pressable> _focusCandidates = new();

        [SerializeField]
        private FocusNavigation _navigation;

        private readonly Subject<PointerEventData> _pressed = new();

        private readonly Subject<PointerEventData> _released = new();

        private readonly Subject<PointerEventData> _clicked = new();

        private readonly Subject<PointerEventData> _entered = new();

        private readonly Subject<PointerEventData> _exited = new();

        private readonly Subject<bool> _focusChanged = new();

        private readonly Subject<BaseEventData> _cancelled = new();

        public Observable<PointerEventData> Pressed => _pressed;

        public Observable<PointerEventData> Released => _released;

        public Observable<PointerEventData> Clicked => _clicked;

        public Observable<PointerEventData> Entered => _entered;

        public Observable<PointerEventData> Exited => _exited;

        public Observable<bool> FocusChanged => _focusChanged;

        public Observable<BaseEventData> Cancelled => _cancelled;

        public bool IsPressing { get; private set; }

        public bool IsEntering { get; private set; }

        public bool IsFocused { get; private set; }

        public FocusNavigation Navigation
        {
            get => _navigation;
            set => _navigation = value;
        }

        internal bool AcceptsInput => IsInteractableInHierarchy.CurrentValue && !IsInputBlockedInHierarchy.CurrentValue;

        private PointerEventData _lastEventData;

        private RefinedStructure _structure;

        internal RefinedStructure Structure => _structure;

        protected virtual void OnPressed(PointerEventData eventData)
        {
            _pressed.OnNext(eventData);
        }

        protected virtual void OnReleased(PointerEventData eventData)
        {
            _released.OnNext(eventData);
        }

        protected virtual void OnClicked(PointerEventData eventData)
        {
            _clicked.OnNext(eventData);
        }

        protected virtual void OnEntered(PointerEventData eventData)
        {
            _entered.OnNext(eventData);
        }

        protected virtual void OnExited(PointerEventData eventData)
        {
            _exited.OnNext(eventData);
        }

        protected virtual void OnFocusChanged(bool isFocused)
        {
            _focusChanged.OnNext(isFocused);
        }

        protected virtual void OnCancelled(BaseEventData eventData)
        {
            _cancelled.OnNext(eventData);
        }

        public void PerformClick()
        {
            if (!AcceptsInput)
                return;

            var eventData = new PointerEventData(EventSystem.current);
            _lastEventData = eventData;
            IsPressing = true;
            OnPressed(eventData);
            IsPressing = false;
            OnReleased(eventData);
            OnClicked(eventData);
        }

        protected override void OnInteractionStateChanged(bool isInteractable)
        {
            if (!isInteractable)
            {
                CancelPress();
                ReleaseFocus();
            }
        }

        protected override void OnDestroy()
        {
            _pressed.Dispose();
            _released.Dispose();
            _clicked.Dispose();
            _entered.Dispose();
            _exited.Dispose();
            _focusChanged.Dispose();
            _cancelled.Dispose();
            base.OnDestroy();
        }

        protected override void OnInputBlockedChanged(bool isInputBlocked)
        {
            if (!isInputBlocked)
                return;

            CancelPress();
            ReleaseFocus();

            if (IsEntering)
            {
                IsEntering = false;
                OnExited(_lastEventData);
            }
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            ResolveStructure();

            if (_structure == null && !_focusCandidates.Contains(this))
            {
                _focusCandidates.Add(this);
            }
        }

        protected override void OnDisable()
        {
            _focusCandidates.Remove(this);

            CancelPress();
            ReleaseFocus();

            if (IsEntering)
            {
                IsEntering = false;
                OnExited(_lastEventData);
            }

            base.OnDisable();
        }

        protected override void OnTransformParentChanged()
        {
            if (_structure != null)
            {
                _structure.NotifyMembershipChanged(false);
            }

            base.OnTransformParentChanged();
            ResolveStructure();

            if (_structure == null)
            {
                if (isActiveAndEnabled && !_focusCandidates.Contains(this))
                {
                    _focusCandidates.Add(this);
                }
            }
            else
            {
                _focusCandidates.Remove(this);
            }
        }

        private void ResolveStructure()
        {
            _structure = RefinedStructure.FindNearest(transform);
        }

        private void CancelPress()
        {
            if (!IsPressing)
                return;

            IsPressing = false;
            OnReleased(_lastEventData);
        }

        private void SetFocused(bool focused)
        {
            if (IsFocused == focused)
                return;

            IsFocused = focused;
            OnFocusChanged(focused);
        }

        private void ReleaseFocus()
        {
            if (EventSystem.current is { } eventSystem && eventSystem.currentSelectedGameObject == gameObject)
            {
                eventSystem.SetSelectedGameObject(null);
            }

            SetFocused(false);
        }

        private Pressable FindNavigationTarget(MoveDirection direction)
        {
            switch (_navigation.Mode)
            {
                case FocusNavigationMode.None:
                    return null;
                case FocusNavigationMode.Explicit:
                    var explicitTarget = _navigation.GetExplicit(direction);
                    return explicitTarget != null && explicitTarget.AcceptsInput ? explicitTarget : null;
                default:
                    var candidates = _structure != null ? _structure.FocusCandidates : _focusCandidates;
                    return FocusNavigationSearch.FindAutomatic(candidates, this, direction);
            }
        }

        void IPointerDownHandler.OnPointerDown(PointerEventData eventData)
        {
            if (!AcceptsInput)
                return;

            OnPointerDown(eventData);
        }

        protected virtual void OnPointerDown(PointerEventData eventData)
        {
            _lastEventData = eventData;

            if (!IsPressing)
            {
                IsPressing = true;
                OnPressed(eventData);
            }
        }

        void IPointerUpHandler.OnPointerUp(PointerEventData eventData)
        {
            if (!AcceptsInput)
                return;

            OnPointerUp(eventData);
        }

        protected virtual void OnPointerUp(PointerEventData eventData)
        {
            if (IsPressing)
            {
                IsPressing = false;
                OnReleased(eventData);

                if (IsEntering)
                {
                    OnClicked(eventData);
                }
            }
        }

        void IPointerEnterHandler.OnPointerEnter(PointerEventData eventData)
        {
            if (!AcceptsInput)
                return;

            _lastEventData = eventData;

            if (!IsEntering)
            {
                IsEntering = true;
                OnEntered(eventData);
            }
        }

        void IPointerExitHandler.OnPointerExit(PointerEventData eventData)
        {
            if (!AcceptsInput)
                return;

            if (IsEntering)
            {
                IsEntering = false;

                if (IsPressing)
                {
                    IsPressing = false;
                    OnReleased(eventData);
                }

                OnExited(eventData);
            }
        }

        void ISelectHandler.OnSelect(BaseEventData eventData)
        {
            if (!AcceptsInput)
            {
                ReleaseFocus();
                return;
            }

            SetFocused(true);
        }

        void IDeselectHandler.OnDeselect(BaseEventData eventData)
        {
            SetFocused(false);
        }

        void IMoveHandler.OnMove(AxisEventData eventData)
        {
            if (!AcceptsInput)
                return;

            OnMove(eventData);
        }

        protected virtual void OnMove(AxisEventData eventData)
        {
            var target = FindNavigationTarget(eventData.moveDir);
            if (target != null && EventSystem.current is { } eventSystem)
            {
                eventSystem.SetSelectedGameObject(target.gameObject);
            }
        }

        void ISubmitHandler.OnSubmit(BaseEventData eventData)
        {
            if (!AcceptsInput)
                return;

            PerformClick();
        }

        void ICancelHandler.OnCancel(BaseEventData eventData)
        {
            if (!AcceptsInput)
                return;

            OnCancelled(eventData);
        }
    }
}
