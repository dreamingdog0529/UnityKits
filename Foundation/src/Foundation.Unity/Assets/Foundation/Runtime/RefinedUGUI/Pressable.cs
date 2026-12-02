using System;
using UnityEngine.EventSystems;

namespace RefinedUGUI
{
    public class Pressable : Interactable, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler
    {
        public event Action<PointerEventData> Pressed;

        public event Action<PointerEventData> Released;

        public event Action<PointerEventData> Clicked;

        public event Action<PointerEventData> Entered;

        public event Action<PointerEventData> Exited;

        public event Action<bool> InteractableStateChanged;

        public bool IsPressing { get; private set; }

        public bool IsEntering { get; private set; }

        private bool AcceptsInput => IsInteractableInHierarchy && !IsInputBlockedInHierarchy;

        private PointerEventData _lastEventData;

        protected virtual void OnPressed(PointerEventData eventData)
        {
            Pressed?.Invoke(eventData);
        }

        protected virtual void OnReleased(PointerEventData eventData)
        {
            Released?.Invoke(eventData);
        }

        protected virtual void OnClicked(PointerEventData eventData)
        {
            Clicked?.Invoke(eventData);
        }

        protected virtual void OnEntered(PointerEventData eventData)
        {
            Entered?.Invoke(eventData);
        }

        protected virtual void OnExited(PointerEventData eventData)
        {
            Exited?.Invoke(eventData);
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

                if (EventSystem.current is { } eventSystem && eventSystem.currentSelectedGameObject == gameObject)
                {
                    eventSystem.SetSelectedGameObject(null);
                }
            }

            InteractableStateChanged?.Invoke(isInteractable);
        }

        protected override void OnInputBlockedChanged(bool isInputBlocked)
        {
            if (!isInputBlocked)
                return;

            CancelPress();

            if (IsEntering)
            {
                IsEntering = false;
                OnExited(_lastEventData);
            }
        }

#pragma warning disable UNT0021 // Unity メッセージは private でも呼ばれ、protected 化は継承面の公開 API を広げ、派生側の同名メッセージと衝突し得るため private のままにする
        private void OnDisable()
        {
            CancelPress();

            if (IsEntering)
            {
                IsEntering = false;
                OnExited(_lastEventData);
            }
        }
#pragma warning restore UNT0021

        private void CancelPress()
        {
            if (!IsPressing)
                return;

            IsPressing = false;
            OnReleased(_lastEventData);
        }

        void IPointerDownHandler.OnPointerDown(PointerEventData eventData)
        {
            if (!AcceptsInput)
                return;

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
    }
}
