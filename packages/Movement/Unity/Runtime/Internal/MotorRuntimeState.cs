using UnityEngine;

namespace UnityKits.Movement
{
    internal sealed class MotorRuntimeState
    {
        public Vector3 Position;
        public float Yaw;
        public float CurrentHeight;
        public Vector3 KinematicVelocity;
        public Vector3 DynamicVelocity;
        public bool IsGrounded;
        public bool WasGrounded;
        public GroundInfo Ground = GroundInfo.None;
        public GroundInfo PreviousGround = GroundInfo.None;
        public Vector2 Input;
        public Vector3 WorldInput;
        public bool UseWorldInput;
        public Vector3 DesiredDirection;
        public float ImpactVelocityY;
        public Vector3 PlatformVelocity;
        public bool JumpAscending;
        public bool SteppedUpThisStep;
        public bool SnappedDownThisStep;
        public bool PoseWarpedThisStep;
        public Vector3 RootMotionDelta;
        public float RootMotionYaw;
        public bool RootMotionHasYaw;

        public Vector3 Velocity => KinematicVelocity + DynamicVelocity;

        public Quaternion Rotation => Quaternion.Euler(0f, Yaw, 0f);

        public bool HasBecomeGrounded => !WasGrounded && IsGrounded;

        public bool HasBecomeUngrounded => WasGrounded && !IsGrounded;

        public void Initialize(Vector3 position, float yaw, float height)
        {
            Position = position;
            Yaw = yaw;
            CurrentHeight = height;
            KinematicVelocity = Vector3.zero;
            DynamicVelocity = Vector3.zero;
            IsGrounded = false;
            WasGrounded = false;
            Ground = GroundInfo.None;
            PreviousGround = GroundInfo.None;
            ImpactVelocityY = 0f;
            PlatformVelocity = Vector3.zero;
            JumpAscending = false;
            SteppedUpThisStep = false;
            SnappedDownThisStep = false;
            PoseWarpedThisStep = false;
            RootMotionDelta = Vector3.zero;
            RootMotionYaw = 0f;
            RootMotionHasYaw = false;
        }

        public void BeginStep()
        {
            WasGrounded = IsGrounded;
            PreviousGround = Ground;
            SteppedUpThisStep = false;
            SnappedDownThisStep = false;
            PoseWarpedThisStep = false;
        }

        public void ClearVelocity()
        {
            KinematicVelocity = Vector3.zero;
            DynamicVelocity = Vector3.zero;
        }

        public void SyncGroundAfterTeleport(GroundInfo ground, bool grounded)
        {
            Ground = ground;
            PreviousGround = ground;
            IsGrounded = grounded;
            WasGrounded = grounded;
            if (grounded)
            {
                JumpAscending = false;
            }
        }
    }
}
