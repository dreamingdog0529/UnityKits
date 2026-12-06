using R3;
using UnityEngine.UIElements;

namespace UnityKits.UI
{
    public abstract class UiViewElement : VisualElement
    {
        private bool _hasAttachedOnce;
        private CompositeDisposable? _attachDisposables;

        protected UiViewElement()
        {
            RegisterCallback<AttachToPanelEvent>(HandleAttachToPanel);
            RegisterCallback<DetachFromPanelEvent>(HandleDetachFromPanel);
        }

        public bool IsAttachedToPanel { get; private set; }

        protected virtual void OnFirstAttach() { }

        protected virtual void OnAttached(CompositeDisposable disposables) { }

        protected virtual void OnDetached() { }

        private void HandleAttachToPanel(AttachToPanelEvent _)
        {
            if (!_hasAttachedOnce)
            {
                _hasAttachedOnce = true;
                OnFirstAttach();
            }

            _attachDisposables?.Dispose();
            _attachDisposables = new CompositeDisposable();
            IsAttachedToPanel = true;
            OnAttached(_attachDisposables);
        }

        private void HandleDetachFromPanel(DetachFromPanelEvent _)
        {
            if (!IsAttachedToPanel)
                return;

            IsAttachedToPanel = false;
            try
            {
                OnDetached();
            }
            finally
            {
                _attachDisposables?.Dispose();
                _attachDisposables = null;
            }
        }
    }
}
