using R3;

namespace UnityKits.Movement
{
    public sealed class CrouchAbility : MovementAbility
    {
        private ReactiveProperty<bool> _crouchedSource;
        private bool _requestPending;
        private bool _requestValue;

        public CrouchAbility(CrouchSettings settings)
        {
            Settings = settings;
        }

        public CrouchSettings Settings { get; }

        public bool IsCrouched { get; private set; }

        public ReadOnlyReactiveProperty<bool> IsCrouchedState { get; private set; }

        public override void OnAttach()
        {
            _crouchedSource = new ReactiveProperty<bool>(IsCrouched);
            IsCrouchedState = _crouchedSource.ToReadOnlyReactiveProperty();
        }

        public override void OnDetach()
        {
            // 取り外しでは頭上の余裕を見ずに立ち姿勢へ戻す。外れたまま背が低いままだと戻す手段が無くなるため
            if (IsCrouched)
            {
                Motor.ApplyCapsuleHeight(Motor.Settings.Height);
                IsCrouched = false;
            }

            _requestPending = false;
            IsCrouchedState?.Dispose();
            _crouchedSource?.Dispose();
            IsCrouchedState = null;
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
            if (_requestValue && !IsCrouched)
            {
                IsCrouched = true;
                _crouchedSource.Value = true;
                Motor.ApplyCapsuleHeight(Settings.CrouchHeight);
            }
            else if (!_requestValue && IsCrouched && Motor.HasStandingHeadroom())
            {
                IsCrouched = false;
                _crouchedSource.Value = false;
                Motor.ApplyCapsuleHeight(Motor.Settings.Height);
            }
        }
    }
}
