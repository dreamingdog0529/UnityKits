using UnityEngine;

namespace UnityKits.Movement
{
    internal sealed class JumpController
    {
        private readonly JumpState _state = new JumpState();
        private bool _jumpPending;
        private bool _jumpReleasePending;
        private bool _jumping;
        private bool _leftByJump;
        private float _jumpBufferTimer;

        public int RemainingJumps => _state.Remaining;

        public void Reset(int maxJumps)
        {
            _jumpPending = false;
            _jumpReleasePending = false;
            _jumping = false;
            _leftByJump = false;
            _jumpBufferTimer = 0f;
            _state.Reset(maxJumps);
        }

        public void CancelPending()
        {
            _jumpPending = false;
            _jumpReleasePending = false;
            _jumpBufferTimer = 0f;
        }

        public bool PressJump(JumpSettings settings)
        {
            if (settings.MaxJumps <= 0 || _jumpPending)
            {
                return false;
            }

            var before = _state.Remaining;
            if (_state.TryConsume())
            {
                _jumpPending = true;
                _jumping = true;
                _jumpBufferTimer = 0f;
            }
            else if (settings.BufferTime > 0f)
            {
                _jumpBufferTimer = settings.BufferTime;
            }

            return _state.Remaining != before;
        }

        public void ReleaseJump(JumpSettings settings, ref Vector3 velocity)
        {
            if (_jumpPending)
            {
                _jumpReleasePending = true;
                _jumping = false;
                return;
            }

            if (_jumping && velocity.y > 0f)
            {
                velocity.y = MotorMath.CutJumpRise(velocity.y, settings.ReleaseVelocityScale);
            }

            _jumping = false;
        }

        public bool TryTakeJumpImpulse(JumpSettings settings, out float impulse)
        {
            if (!_jumpPending)
            {
                impulse = 0f;
                return false;
            }

            impulse = settings.Impulse;
            if (_jumpReleasePending)
            {
                impulse = MotorMath.CutJumpRise(impulse, settings.ReleaseVelocityScale);
                _jumpReleasePending = false;
            }

            _jumpPending = false;
            _leftByJump = true;
            return true;
        }

        public void NotifyImpulseDeparture()
        {
            _leftByJump = true;
        }

        public bool OnGroundedChanged(bool isGrounded, JumpSettings settings)
        {
            var before = _state.Remaining;
            if (isGrounded)
            {
                _state.SetMaxJumps(settings.MaxJumps);
                _state.OnGrounded();
                _jumping = false;
                _leftByJump = false;
            }
            else
            {
                _state.OnLeftGround(_leftByJump);
            }

            return _state.Remaining != before;
        }

        public bool TickAfterStep(float deltaTime, bool isGrounded, JumpSettings settings)
        {
            var before = _state.Remaining;
            if (!isGrounded)
            {
                _state.TickAirborne(deltaTime, settings.CoyoteTime);
                if (_jumpBufferTimer > 0f)
                {
                    _jumpBufferTimer -= deltaTime;
                }
            }

            if (isGrounded && _jumpBufferTimer > 0f)
            {
                _jumpBufferTimer = 0f;
                if (settings.MaxJumps > 0 && _state.TryConsume())
                {
                    _jumpPending = true;
                    _jumping = true;
                    _jumpReleasePending = false;
                }
            }

            return _state.Remaining != before;
        }
    }
}
