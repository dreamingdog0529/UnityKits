namespace UnityKits.Movement
{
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

        public void SetMaxJumps(int maxJumps)
        {
            _maxJumps = maxJumps;
        }

        public void OnGrounded()
        {
            Remaining = _maxJumps;
            ClearCoyote();
        }

        public void OnLeftGround(bool byJumping)
        {
            ClearCoyote();
            _coyoteArmed = !byJumping;
        }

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
