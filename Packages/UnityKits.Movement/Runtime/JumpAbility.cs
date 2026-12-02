namespace UnityKits.Movement
{
    public sealed class JumpAbility : MovementAbility
    {
        private readonly JumpState _jumpState = new JumpState();
        private bool _jumpPending;
        private bool _jumpReleasePending;
        private bool _jumping;
        private bool _leftByJump;
        private float _jumpBufferTimer;

        public JumpAbility(JumpSettings settings)
        {
            Settings = settings;
        }

        public JumpSettings Settings { get; }

        public int RemainingJumps => _jumpState.Remaining;

        public override void OnAttach()
        {
            _jumpPending = false;
            _jumpReleasePending = false;
            _jumping = false;
            _leftByJump = false;
            _jumpBufferTimer = 0f;
            _jumpState.Reset(Settings.MaxJumps);

            if (Motor.IsGrounded)
            {
                _jumpState.OnGrounded();
            }
        }

        // テレポートで位置が飛んだら予約済みのジャンプを取り消す。先行入力の残り時間は触らない
        public override void OnTeleported()
        {
            _jumpPending = false;
            _jumpReleasePending = false;
        }

        public void PressJump()
        {
            if (_jumpPending)
            {
                return;
            }

            if (_jumpState.TryConsume())
            {
                _jumpPending = true;
                _jumping = true;
                _jumpBufferTimer = 0f;
            }
            else if (Settings.JumpBufferTime > 0f)
            {
                _jumpBufferTimer = Settings.JumpBufferTime;
            }
        }

        public void ReleaseJump()
        {
            if (_jumpPending)
            {
                _jumpReleasePending = true;
                _jumping = false;
                return;
            }

            if (_jumping && Motor.Velocity.y > 0f)
            {
                Motor.SetVerticalVelocity(MotorMath.CutJumpRise(Motor.Velocity.y, Settings.JumpReleaseVelocityScale));
            }

            _jumping = false;
        }

        public bool TryTakeJumpImpulse(out float impulse)
        {
            if (!_jumpPending)
            {
                impulse = 0f;
                return false;
            }

            impulse = Settings.JumpImpulse;
            if (_jumpReleasePending)
            {
                impulse = MotorMath.CutJumpRise(impulse, Settings.JumpReleaseVelocityScale);
                _jumpReleasePending = false;
            }

            _jumpPending = false;
            _leftByJump = true;
            return true;
        }

        public override void OnImpulseDeparture()
        {
            _leftByJump = true;
        }

        public override void OnGroundedChanged(bool grounded)
        {
            if (grounded)
            {
                _jumpState.SetMaxJumps(Settings.MaxJumps);
                _jumpState.OnGrounded();
                _jumping = false;
                _leftByJump = false;
            }
            else
            {
                _jumpState.OnLeftGround(_leftByJump);
            }
        }

        protected override void OnEnabled()
        {
            if (Motor.IsGrounded)
            {
                _jumpState.SetMaxJumps(Settings.MaxJumps);
                _jumpState.OnGrounded();
                _jumping = false;
                _leftByJump = false;
            }
            else
            {
                _jumpState.OnLeftGround(_leftByJump);
            }
        }

        public override void OnStepEnd(in AbilityFrame frame)
        {
            if (!frame.LocomotionOwnedVelocity)
            {
                return;
            }

            if (!Motor.IsGrounded)
            {
                _jumpState.TickAirborne(frame.DeltaTime, Settings.CoyoteTime);
                if (_jumpBufferTimer > 0f)
                {
                    _jumpBufferTimer -= frame.DeltaTime;
                }
            }

            if (Motor.IsGrounded && _jumpBufferTimer > 0f)
            {
                _jumpBufferTimer = 0f;
                if (_jumpState.TryConsume())
                {
                    _jumpPending = true;
                    _jumping = true;
                    _jumpReleasePending = false;
                }
            }
        }
    }
}
