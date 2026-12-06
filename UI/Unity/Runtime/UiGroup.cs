using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.UI
{
    public sealed class UiGroup : IDisposable
    {
        private readonly VisualElement _root;
        private PickingMode _savedPickingMode;
        private bool _hasSavedPickingMode;
        private bool _isInputBlocked;
        private bool _disposed;

        public UiGroup(VisualElement root)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            RegisterBlockerCallbacks();
        }

        public VisualElement Root => _root;

        public float Alpha
        {
            get
            {
                var opacity = _root.style.opacity;
                if (opacity.keyword == StyleKeyword.Undefined)
                    return _root.panel is not null ? _root.resolvedStyle.opacity : 1f;

                return opacity.value;
            }
            set => _root.style.opacity = Mathf.Clamp01(value);
        }

        public bool Interactable
        {
            get => _root.enabledSelf;
            set
            {
                _root.SetEnabled(value);
                if (!value)
                    _root.BlurDescendantFocus();
            }
        }

        public bool IsInputBlocked
        {
            get => _isInputBlocked;
            set
            {
                if (_isInputBlocked == value)
                    return;

                _isInputBlocked = value;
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
            IsInputBlocked = false;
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
            if (!_isInputBlocked)
                return;

            evt.StopImmediatePropagation();
        }
    }
}
