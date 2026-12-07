using Unity.Burst;
using Unity.Entities;

namespace UnityKits.Movement.Core
{
    public struct MotorJumpState : IComponentData
    {
        public const byte FlagCoyoteArmed = 1 << 0;
        public const byte FlagConsumedSinceLeaving = 1 << 1;
        public const byte FlagCoyoteExpired = 1 << 2;
        public const byte FlagJumpPending = 1 << 3;
        public const byte FlagJumpReleasePending = 1 << 4;
        public const byte FlagJumping = 1 << 5;
        public const byte FlagLeftByJump = 1 << 6;

        public int MaxJumps;
        public int Remaining;
        public float AirborneTime;
        public float BufferTimer;
        public byte Flags;

        private bool HasFlag(byte mask) => (Flags & mask) != 0;

        private void SetFlag(byte mask, bool value)
        {
            if (value)
            {
                Flags |= mask;
            }
            else
            {
                Flags &= (byte)~mask;
            }
        }

        public void Reset(int maxJumps)
        {
            MaxJumps = maxJumps;
            Remaining = 0;
            AirborneTime = 0f;
            BufferTimer = 0f;
            Flags = 0;
        }

        public void SetMaxJumps(int maxJumps)
        {
            MaxJumps = maxJumps;
        }

        public void ClearCoyote()
        {
            Flags &= unchecked((byte)~(FlagCoyoteArmed | FlagConsumedSinceLeaving | FlagCoyoteExpired));
            AirborneTime = 0f;
        }

        public void CancelPending()
        {
            Flags &= unchecked((byte)~(FlagJumpPending | FlagJumpReleasePending));
            BufferTimer = 0f;
        }

        public void OnGrounded()
        {
            Remaining = MaxJumps;
            ClearCoyote();
        }

        public void OnLeftGround(bool byJumping)
        {
            ClearCoyote();
            SetFlag(FlagCoyoteArmed, !byJumping);
        }

        public void TickAirborne(float deltaTime, float coyoteTime)
        {
            if (
                !HasFlag(FlagCoyoteArmed)
                || HasFlag(FlagCoyoteExpired)
                || HasFlag(FlagConsumedSinceLeaving)
                || coyoteTime <= 0f
            )
            {
                return;
            }

            AirborneTime += deltaTime;
            if (AirborneTime >= coyoteTime)
            {
                SetFlag(FlagCoyoteExpired, true);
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
            if (HasFlag(FlagCoyoteArmed))
            {
                SetFlag(FlagConsumedSinceLeaving, true);
            }

            return true;
        }

        public bool PressJump(in JumpBlob settings)
        {
            if (settings.MaxJumps <= 0 || HasFlag(FlagJumpPending))
            {
                return false;
            }

            var before = Remaining;
            if (TryConsume())
            {
                SetFlag(FlagJumpPending, true);
                SetFlag(FlagJumping, true);
                BufferTimer = 0f;
            }
            else if (settings.BufferTime > 0f)
            {
                BufferTimer = settings.BufferTime;
            }

            return Remaining != before;
        }

        public void ReleaseJump(in JumpBlob settings, ref float verticalVelocity)
        {
            if (HasFlag(FlagJumpPending))
            {
                SetFlag(FlagJumpReleasePending, true);
                SetFlag(FlagJumping, false);
                return;
            }

            if (HasFlag(FlagJumping) && verticalVelocity > 0f)
            {
                verticalVelocity = MotorMathBurst.CutJumpRise(verticalVelocity, settings.ReleaseVelocityScale);
            }

            SetFlag(FlagJumping, false);
        }

        public bool TryTakeJumpImpulse(in JumpBlob settings, out float impulse)
        {
            if (!HasFlag(FlagJumpPending))
            {
                impulse = 0f;
                return false;
            }

            impulse = settings.Impulse;
            if (HasFlag(FlagJumpReleasePending))
            {
                impulse = MotorMathBurst.CutJumpRise(impulse, settings.ReleaseVelocityScale);
                SetFlag(FlagJumpReleasePending, false);
            }

            SetFlag(FlagJumpPending, false);
            SetFlag(FlagLeftByJump, true);
            return true;
        }

        public void NotifyImpulseDeparture()
        {
            SetFlag(FlagLeftByJump, true);
        }

        public bool OnGroundedChanged(bool isGrounded, in JumpBlob settings)
        {
            var before = Remaining;
            if (isGrounded)
            {
                SetMaxJumps(settings.MaxJumps);
                OnGrounded();
                SetFlag(FlagJumping, false);
                SetFlag(FlagLeftByJump, false);
            }
            else
            {
                OnLeftGround(HasFlag(FlagLeftByJump));
            }

            return Remaining != before;
        }

        public bool TickAfterStep(float deltaTime, bool isGrounded, in JumpBlob settings)
        {
            var before = Remaining;
            if (!isGrounded)
            {
                TickAirborne(deltaTime, settings.CoyoteTime);
                if (BufferTimer > 0f)
                {
                    BufferTimer -= deltaTime;
                }
            }

            if (isGrounded && BufferTimer > 0f)
            {
                BufferTimer = 0f;
                if (settings.MaxJumps > 0 && TryConsume())
                {
                    SetFlag(FlagJumpPending, true);
                    SetFlag(FlagJumping, true);
                    SetFlag(FlagJumpReleasePending, false);
                }
            }

            return Remaining != before;
        }
    }
}
