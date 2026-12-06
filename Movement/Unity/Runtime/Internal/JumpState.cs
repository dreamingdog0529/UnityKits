using UnityKits.Movement.Core;

namespace UnityKits.Movement
{
    internal sealed class JumpState
    {
        private MotorJumpState _state;

        public int Remaining => _state.Remaining;

        public void Reset(int maxJumps) => _state.Reset(maxJumps);

        public void SetMaxJumps(int maxJumps) => _state.SetMaxJumps(maxJumps);

        public void OnGrounded() => _state.OnGrounded();

        public void OnLeftGround(bool byJumping) => _state.OnLeftGround(byJumping);

        public void TickAirborne(float deltaTime, float coyoteTime) => _state.TickAirborne(deltaTime, coyoteTime);

        public bool TryConsume() => _state.TryConsume();
    }
}
