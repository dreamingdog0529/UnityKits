using R3;

namespace UnityKits.Movement
{
    // しゃがみのアビリティ。カプセルの背丈としずんだ状態を持ち、
    // 最高速度の下げ幅は通常移動がここを参照して決める。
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
            // 外れたまま背が低いままだと戻す手段が無くなるので、頭上の余裕を
            // 見ずに立ち姿勢へ戻す。開けた場所では足元は動かない。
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

        // しゃがみを予約する。次の物理ステップの先頭で、足元を保ったまま背が低くなる。
        public void Crouch()
        {
            _requestPending = true;
            _requestValue = true;
        }

        // 立ち上がりを予約する。頭上に余裕が無ければ要求は捨てられ、しゃがんだままになる。
        public void UnCrouch()
        {
            _requestPending = true;
            _requestValue = false;
        }

        public override void OnStepStart(in AbilityStep step)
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
