namespace UnityKits.Movement
{
    // ジャンプのアビリティ。回数の管理（コヨーテタイム込み）と、押した・離したの
    // 予約を持つ。速度そのものは決めず、通常移動が鉛直成分を取りに来る。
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

        // 残っているジャンプ回数。
        public int RemainingJumps => _jumpState.Remaining;

        public override void OnAttach()
        {
            // 付け直したときに前回の予約や記録が残らないよう、まず全部消す。
            _jumpPending = false;
            _jumpReleasePending = false;
            _jumping = false;
            _leftByJump = false;
            _jumpBufferTimer = 0f;
            _jumpState.Reset(Settings.MaxJumps);

            // 接地の通知は変化したときだけ来る。すでに接地しているモーターへ
            // 付けた場合は、その場で満タンにしておく。
            if (Motor.IsGrounded)
            {
                _jumpState.OnGrounded();
            }
        }

        // テレポートで位置が飛んだら、予約済みのジャンプを取り消す。
        // 先行入力の残り時間は触らない。無効の間にも届く知らせなので、
        // 無効化する前に残した予約もここで消える。
        public override void OnTeleported()
        {
            _jumpPending = false;
            _jumpReleasePending = false;
        }

        // ジャンプを予約する。回数が残っている場合だけ、次の物理ステップで跳ぶ。
        // まだ適用されていない予約がある間は、追加で消費しない（1回の予約に1消費）。
        // 回数が残っていない場合は、先行入力として少しだけ覚えておき、
        // その間に着地したら着地したステップで跳ぶ。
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

        // ジャンプを離したときに呼ぶ。上昇中なら上昇を弱めて打ち切る。
        // まだ予約の適用前なら、離した事実だけを残し、適用時に上昇を弱める。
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
                Motor.SetVerticalVelocity(
                    MotorMath.CutJumpRise(Motor.Velocity.y, Settings.JumpReleaseVelocityScale)
                );
            }

            _jumping = false;
        }

        // 予約があれば、このステップの鉛直速度として使う初速を取り出す。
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
                // 押してすぐ離した場合は、適用の時点で上昇を弱める。
                impulse = MotorMath.CutJumpRise(impulse, Settings.JumpReleaseVelocityScale);
                _jumpReleasePending = false;
            }

            _jumpPending = false;
            _leftByJump = true;
            return true;
        }

        // ジャンプ以外の理由（Launch や上向きの外力）で離れることを記録する。
        // 次に地面を離れるとき、コヨーテタイムは仕掛からない。
        public override void OnImpulseDeparture()
        {
            _leftByJump = true;
        }

        public override void OnGroundedChanged(bool grounded)
        {
            if (grounded)
            {
                // 上限は接地のたびに拾い直す。空中で設定を変えても、
                // 次の接地から反映される。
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
            // 無効の間は接地の変化を受け取れない。有効に戻った時点で
            // 今の接地状態に合わせ直し、回数の回復やコヨーテの開始を
            // 取りこぼさないようにする。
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

        public override void OnStepEnd(in AbilityStep step)
        {
            // 通常移動が速度を担っていない間は、コヨーテの計時も先行入力の
            // 発火も止める。再開は通常移動が戻ってから。
            if (!step.LocomotionOwnedVelocity)
            {
                return;
            }

            if (!Motor.IsGrounded)
            {
                // 空中にいる間はコヨーテの猶予と先行入力の残り時間を数える。
                _jumpState.TickAirborne(step.DeltaTime, Settings.CoyoteTime);
                if (_jumpBufferTimer > 0f)
                {
                    _jumpBufferTimer -= step.DeltaTime;
                }
            }

            // 先行入力が残っている間に接地したら、その場でジャンプに変える。
            // 発火より前に来ていた離しは、このジャンプには効かない（離した時点では
            // まだ跳んでいないため）。発火後に来た離しは通常どおり予約側で受ける。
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
