using R3;

namespace UnityKits.Movement
{
    public sealed class CrouchAbility : MovementAbility
    {
        private ReactiveProperty<bool> _crouchedSource;
        private ReadOnlyReactiveProperty<bool> _crouchedState;
        private bool _requestPending;
        private bool _requestValue;

        public CrouchAbility(CrouchSettings settings)
        {
            Settings = settings;
        }

        public CrouchSettings Settings { get; }

        public ReadOnlyReactiveProperty<bool> IsCrouched => _crouchedState;

        public override void OnAttach()
        {
            _crouchedSource = new ReactiveProperty<bool>(false);
            _crouchedState = _crouchedSource.ToReadOnlyReactiveProperty();
        }

        public override void OnDetach()
        {
            // 取り外しでは頭上の余裕を見ずに立ち姿勢へ戻す。外れたまま背が低いままだと戻す手段が無くなるため
            if (_crouchedSource.Value)
            {
                Motor.ApplyCapsuleHeight(Motor.Settings.Height);
                _crouchedSource.Value = false;
            }

            _requestPending = false;
            _crouchedState?.Dispose();
            _crouchedSource?.Dispose();
            _crouchedState = null;
            _crouchedSource = null;
        }

        public void Crouch()
        {
            _requestPending = true;
            _requestValue = true;
        }

        public void UnCrouch()
        {
            _requestPending = true;
            _requestValue = false;
        }

        public override void OnStepStart(in AbilityFrame frame)
        {
            if (!_requestPending)
            {
                return;
            }

            _requestPending = false;
            if (_requestValue && !_crouchedSource.Value)
            {
                _crouchedSource.Value = true;
                Motor.ApplyCapsuleHeight(Settings.CrouchHeight);
            }
            else if (!_requestValue && _crouchedSource.Value && Motor.HasStandingHeadroom())
            {
                _crouchedSource.Value = false;
                Motor.ApplyCapsuleHeight(Motor.Settings.Height);
            }
        }
    }
}
