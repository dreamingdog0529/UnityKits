using System;
using UnityEngine.UIElements;

namespace UnityKits.UI
{
    public sealed class UiInputBlocker : IDisposable
    {
        private readonly VisualElement _root;
        private PickingMode _savedPickingMode;
        private bool _hasSavedPickingMode;
        private bool _isBlocked;
        private bool _disposed;

        public UiInputBlocker(VisualElement root)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            RegisterBlockerCallbacks();
        }

        public VisualElement Root => _root;

        public bool IsBlocked
        {
            get => _isBlocked;
            set
            {
                if (_disposed && value)
                    throw new ObjectDisposedException(nameof(UiInputBlocker));

                if (_isBlocked == value)
                    return;

                _isBlocked = value;
                if (value)
                {
                    if (!_hasSavedPickingMode)
                    {
                        _savedPickingMode = _root.pickingMode;
                        _hasSavedPickingMode = true;
                    }

                    _root.pickingMode = PickingMode.Ignore;
                    _root.AddToClassList(UiVisualElementExtensions.InputBlockedClassName);
                    _root.BlurDescendantFocus();
                }
                else
                {
                    _root.RemoveFromClassList(UiVisualElementExtensions.InputBlockedClassName);
                    if (_hasSavedPickingMode)
                    {
                        _root.pickingMode = _savedPickingMode;
                        _hasSavedPickingMode = false;
                    }
                }
            }
        }

        public bool AcceptsInput => _root.AcceptsInput();

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            IsBlocked = false;
            UnregisterBlockerCallbacks();
        }

        private void RegisterBlockerCallbacks()
        {
            _root.RegisterCallback<PointerDownEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.RegisterCallback<PointerUpEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.RegisterCallback<PointerMoveEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.RegisterCallback<ClickEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.RegisterCallback<WheelEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.RegisterCallback<NavigationMoveEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.RegisterCallback<NavigationSubmitEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.RegisterCallback<NavigationCancelEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.RegisterCallback<KeyDownEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
        }

        private void UnregisterBlockerCallbacks()
        {
            _root.UnregisterCallback<PointerDownEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.UnregisterCallback<PointerUpEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.UnregisterCallback<PointerMoveEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.UnregisterCallback<ClickEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.UnregisterCallback<WheelEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.UnregisterCallback<NavigationMoveEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.UnregisterCallback<NavigationSubmitEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.UnregisterCallback<NavigationCancelEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
            _root.UnregisterCallback<KeyDownEvent>(OnBlockedEvent, TrickleDown.TrickleDown);
        }

        private void OnBlockedEvent(EventBase evt)
        {
            if (!_isBlocked)
                return;

            evt.StopImmediatePropagation();
        }
    }
}
