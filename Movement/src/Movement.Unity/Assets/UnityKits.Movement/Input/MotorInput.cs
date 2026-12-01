using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Movement.Input
{
    // Input System のアクションをモーターの操作へつなぐ橋渡し。
    // 移動は毎フレーム読み、ジャンプとしゃがみは押下・解放のイベントで渡す。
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

        private void OnEnable()
        {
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

            // しゃがみの状態は CrouchAbility が持つ。付いていないモーターでは何もしない。
            var crouch = _motor.GetAbility<CrouchAbility>();
            if (crouch == null)
            {
                return;
            }

            if (_crouchToggle)
            {
                if (crouch.IsCrouched)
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
