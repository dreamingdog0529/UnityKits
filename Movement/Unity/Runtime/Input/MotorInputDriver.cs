using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Movement
{
    public sealed class MotorInputDriver : MonoBehaviour
    {
        [SerializeField]
        private CharacterMotor _motor;

        [SerializeField]
        private InputActionReference _moveAction;

        [SerializeField]
        private InputActionReference _jumpAction;

        [SerializeField]
        private InputActionReference _crouchAction;

        [SerializeField]
        private bool _crouchToggle = true;

        private readonly List<AbilityBinding> _abilityBindings = new List<AbilityBinding>();
        private bool _isActive;

        public CharacterMotor Motor
        {
            get => _motor;
            set => _motor = value;
        }

        public InputActionReference MoveAction
        {
            get => _moveAction;
            set => _moveAction = value;
        }

        public InputActionReference JumpAction
        {
            get => _jumpAction;
            set => _jumpAction = value;
        }

        public InputActionReference CrouchAction
        {
            get => _crouchAction;
            set => _crouchAction = value;
        }

        public bool CrouchToggle
        {
            get => _crouchToggle;
            set => _crouchToggle = value;
        }

        public IDisposable BindAbility<TAbility>(
            InputActionReference action,
            Action<TAbility> started,
            Action<TAbility> canceled = null
        )
            where TAbility : MovementAbility
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            if (started == null)
            {
                throw new ArgumentNullException(nameof(started));
            }

            var binding = new AbilityBinding(
                this,
                action,
                _ => InvokeAbility(started),
                canceled != null ? _ => InvokeAbility(canceled) : null
            );
            _abilityBindings.Add(binding);
            if (_isActive)
            {
                binding.Wire();
            }

            return binding;
        }

        private void InvokeAbility<TAbility>(Action<TAbility> handler)
            where TAbility : MovementAbility
        {
            if (_motor == null)
            {
                return;
            }

            if (_motor.TryGetAbility<TAbility>(out var ability) && ability.IsEnabled)
            {
                handler(ability);
            }
        }

        private void RemoveAbilityBinding(AbilityBinding binding)
        {
            _abilityBindings.Remove(binding);
        }

        private void OnEnable()
        {
            _isActive = true;
            for (var i = 0; i < _abilityBindings.Count; i++)
            {
                _abilityBindings[i].Wire();
            }

            if (_moveAction != null)
            {
                _moveAction.action.Enable();
            }

            if (_jumpAction != null)
            {
                _jumpAction.action.started += OnJumpStarted;
                _jumpAction.action.canceled += OnJumpCanceled;
                _jumpAction.action.Enable();
            }

            if (_crouchAction != null)
            {
                _crouchAction.action.started += OnCrouchStarted;
                _crouchAction.action.canceled += OnCrouchCanceled;
                _crouchAction.action.Enable();
            }
        }

        private void OnDisable()
        {
            _isActive = false;
            for (var i = 0; i < _abilityBindings.Count; i++)
            {
                _abilityBindings[i].Unwire();
            }

            if (_moveAction != null)
            {
                _moveAction.action.Disable();
            }

            if (_jumpAction != null)
            {
                _jumpAction.action.started -= OnJumpStarted;
                _jumpAction.action.canceled -= OnJumpCanceled;
                _jumpAction.action.Disable();
            }

            if (_crouchAction != null)
            {
                _crouchAction.action.started -= OnCrouchStarted;
                _crouchAction.action.canceled -= OnCrouchCanceled;
                _crouchAction.action.Disable();
            }
        }

        private void OnDestroy()
        {
            for (var i = _abilityBindings.Count - 1; i >= 0; i--)
            {
                _abilityBindings[i].Unwire();
            }

            _abilityBindings.Clear();
        }

        private void Update()
        {
            if (_motor == null || _moveAction == null)
            {
                return;
            }

            _motor.Move(_moveAction.action.ReadValue<Vector2>());
        }

        private void OnJumpStarted(InputAction.CallbackContext context) => ApplyJumpDown();

        private void OnJumpCanceled(InputAction.CallbackContext context) => ApplyJumpUp();

        private void OnCrouchStarted(InputAction.CallbackContext context) => ApplyCrouchPressed();

        private void OnCrouchCanceled(InputAction.CallbackContext context) => ApplyCrouchReleased();

        internal void ApplyJumpDown()
        {
            if (_motor != null)
            {
                _motor.Jump();
            }
        }

        internal void ApplyJumpUp()
        {
            if (_motor != null)
            {
                _motor.StopJumping();
            }
        }

        internal void ApplyCrouchPressed()
        {
            if (_motor == null)
            {
                return;
            }

            if (_crouchToggle)
            {
                _motor.SetCrouching(!_motor.IsCrouching);
            }
            else
            {
                _motor.SetCrouching(true);
            }
        }

        internal void ApplyCrouchReleased()
        {
            if (_motor == null || _crouchToggle)
            {
                return;
            }

            _motor.SetCrouching(false);
        }

        private sealed class AbilityBinding : IDisposable
        {
            private readonly MotorInputDriver _owner;
            private readonly InputActionReference _actionReference;
            private readonly Action<InputAction.CallbackContext> _onStarted;
            private readonly Action<InputAction.CallbackContext> _onCanceled;
            private InputAction _wiredAction;
            private bool _disposed;

            public AbilityBinding(
                MotorInputDriver owner,
                InputActionReference actionReference,
                Action<InputAction.CallbackContext> onStarted,
                Action<InputAction.CallbackContext> onCanceled
            )
            {
                _owner = owner;
                _actionReference = actionReference;
                _onStarted = onStarted;
                _onCanceled = onCanceled;
            }

            public void Wire()
            {
                if (_disposed || _wiredAction != null || _actionReference == null)
                {
                    return;
                }

                var action = _actionReference.action;
                if (action == null)
                {
                    return;
                }

                _wiredAction = action;
                _wiredAction.started += _onStarted;
                if (_onCanceled != null)
                {
                    _wiredAction.canceled += _onCanceled;
                }

                _wiredAction.Enable();
            }

            public void Unwire()
            {
                if (_wiredAction == null)
                {
                    return;
                }

                _wiredAction.started -= _onStarted;
                if (_onCanceled != null)
                {
                    _wiredAction.canceled -= _onCanceled;
                }

                _wiredAction.Disable();
                _wiredAction = null;
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                Unwire();
                if (_owner != null)
                {
                    _owner.RemoveAbilityBinding(this);
                }
            }
        }
    }
}
