using System;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Movement.Input
{
    [Serializable]
    public sealed class MotorActionBinding
    {
        [SerializeField]
        private string _name;

        [SerializeField]
        private InputActionReference _action;

        private readonly Subject<Unit> _pressed = new Subject<Unit>();
        private readonly Subject<Unit> _released = new Subject<Unit>();
        private bool _isWired;

        public MotorActionBinding() { }

        public MotorActionBinding(string name, InputActionReference action)
        {
            _name = name;
            _action = action;
        }

        public string Name => _name;

        public InputActionReference Action => _action;

        public Observable<Unit> Pressed => _pressed;

        public Observable<Unit> Released => _released;

        public bool IsPressed => _action != null && _action.action.IsPressed();

        internal void Wire()
        {
            if (_isWired || _action == null)
            {
                return;
            }

            _action.action.started += OnStarted;
            _action.action.canceled += OnCanceled;
            _action.action.Enable();
            _isWired = true;
        }

        internal void Unwire()
        {
            if (!_isWired || _action == null)
            {
                return;
            }

            _action.action.started -= OnStarted;
            _action.action.canceled -= OnCanceled;
            _action.action.Disable();
            _isWired = false;
        }

        private void OnStarted(InputAction.CallbackContext context) => _pressed.OnNext(Unit.Default);

        private void OnCanceled(InputAction.CallbackContext context) => _released.OnNext(Unit.Default);
    }
}
