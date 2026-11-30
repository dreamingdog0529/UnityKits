namespace UnityKits.Movement
{
    // ジャンプ回数の管理。接地している間だけ満タンに戻る。
    // 地面を離れた直後の猶予（コヨーテタイム）もここで数える。
    internal sealed class JumpState
    {
        private int _maxJumps;
        private bool _coyoteArmed;
        private bool _consumedSinceLeaving;
        private bool _coyoteExpired;
        private float _airborneTime;

        public int Remaining { get; private set; }

        public void Reset(int maxJumps)
        {
            _maxJumps = maxJumps;
            Remaining = 0;
            ClearCoyote();
        }

        // 上限だけを差し替える。回数の回復は OnGrounded の役目。
        public void SetMaxJumps(int maxJumps)
        {
            _maxJumps = maxJumps;
        }

        public void OnGrounded()
        {
            Remaining = _maxJumps;
            ClearCoyote();
        }

        // 地面を離れたときに呼ぶ。ジャンプで離れた場合はコヨーテを仕掛けない。
        public void OnLeftGround(bool byJumping)
        {
            ClearCoyote();
            _coyoteArmed = !byJumping;
        }

        // 空中にいる間、毎ステップ呼ぶ。猶予を過ぎたら地上ジャンプの分を1つ失効させる。
        // 離れてから回数を消費していたら、その分が地上ジャンプの代わりなので失効させない。
        public void TickAirborne(float deltaTime, float coyoteTime)
        {
            if (!_coyoteArmed || _coyoteExpired || _consumedSinceLeaving || coyoteTime <= 0f)
            {
                return;
            }

            _airborneTime += deltaTime;
            if (_airborneTime >= coyoteTime)
            {
                _coyoteExpired = true;
                if (Remaining > 0)
                {
                    Remaining--;
                }
            }
        }

        public bool TryConsume()
        {
            if (Remaining <= 0)
            {
                return false;
            }

            Remaining--;
            if (_coyoteArmed)
            {
                _consumedSinceLeaving = true;
            }

            return true;
        }

        private void ClearCoyote()
        {
            _coyoteArmed = false;
            _consumedSinceLeaving = false;
            _coyoteExpired = false;
            _airborneTime = 0f;
        }
    }
}
