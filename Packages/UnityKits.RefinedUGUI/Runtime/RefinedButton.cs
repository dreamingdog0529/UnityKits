using R3;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI
{
    public class RefinedButton : RefinedSelectable, IPointerClickHandler, ISubmitHandler
    {
        private readonly Subject<Unit> _clicked = new();

        public Observable<Unit> Clicked => _clicked;

        public void PerformClick()
        {
            if (!AcceptsInput)
                return;

            OnClicked();
        }

        protected virtual void OnClicked()
        {
            _clicked.OnNext(Unit.Default);
        }

        protected override void OnDestroy()
        {
            _clicked.OnCompleted();
            _clicked.Dispose();
            base.OnDestroy();
        }

        void IPointerClickHandler.OnPointerClick(PointerEventData eventData)
        {
            if (eventData != null && eventData.button != PointerEventData.InputButton.Left)
                return;

            PerformClick();
        }

        void ISubmitHandler.OnSubmit(BaseEventData eventData)
        {
            PerformClick();
        }
    }
}
