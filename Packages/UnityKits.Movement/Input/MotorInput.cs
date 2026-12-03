using System;
using System.Collections.Generic;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Movement.Input
{
    public sealed class MotorInput : MonoBehaviour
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

        [SerializeField]
        private List<MotorActionBinding> _extraActions = new List<MotorActionBinding>();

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

        public IReadOnlyList<MotorActionBinding> ExtraActions => _extraActions;

        public MotorActionBinding FindExtraAction(string name)
        {
            for (var i = 0; i < _extraActions.Count; i++)
            {
                if (string.Equals(_extraActions[i].Name, name, StringComparison.Ordinal))
                {
                    return _extraActions[i];
                }
            }

            return null;
        }

        public MotorActionBinding AddExtraAction(string name, InputActionReference action)
        {
            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException("追加アクションの名前が空である", nameof(name));
            }

            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            if (FindExtraAction(name) != null)
            {
                throw new ArgumentException("同じ名前の追加アクションが既にある", nameof(name));
            }

            var binding = new MotorActionBinding(name, action);
            _extraActions.Add(binding);
            if (_isActive)
            {
                binding.Wire();
            }

            return binding;
        }

        public bool RemoveExtraAction(string name)
        {
            var binding = FindExtraAction(name);
            if (binding == null)
            {
                return false;
            }

            binding.Unwire();
            return _extraActions.Remove(binding);
        }

        public IDisposable BindAbility<TAbility>(MotorActionBinding binding, Action<TAbility> pressed, Action<TAbility> released = null)
            where TAbility : MovementAbility
        {
            if (binding == null)
            {
                throw new ArgumentNullException(nameof(binding));
            }

            if (pressed == null)
            {
                throw new ArgumentNullException(nameof(pressed));
            }

            var subscriptions = new CompositeDisposable();
            binding.Pressed.Subscribe(_ => InvokeAbility(pressed)).AddTo(subscriptions);
            if (released != null)
            {
                binding.Released.Subscribe(_ => InvokeAbility(released)).AddTo(subscriptions);
            }

            return subscriptions;
        }

        private void InvokeAbility<TAbility>(Action<TAbility> handler)
            where TAbility : MovementAbility
        {
            if (_motor == null)
            {
                return;
            }

            var ability = _motor.GetAbility<TAbility>();
            if (ability != null && ability.IsEnabled)
            {
                handler(ability);
            }
        }

        private void OnEnable()
        {
            _isActive = true;
            for (var i = 0; i < _extraActions.Count; i++)
            {
                _extraActions[i].Wire();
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
            for (var i = 0; i < _extraActions.Count; i++)
            {
                _extraActions[i].Unwire();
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

            var crouch = _motor.GetAbility<CrouchAbility>();
            if (crouch == null)
            {
                return;
            }

            if (_crouchToggle)
            {
                if (crouch.IsCrouched.CurrentValue)
                {
                    _motor.UnCrouch();
                }
                else
                {
                    _motor.Crouch();
                }
            }
            else
            {
                _motor.Crouch();
            }
        }

        internal void ApplyCrouchReleased()
        {
            if (_motor == null || _crouchToggle)
            {
                return;
            }

            _motor.UnCrouch();
        }
    }
}
