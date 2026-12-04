using UnityEngine;

namespace UnityKits.Movement
{
    internal static class LocomotionController
    {
        private const float GroundStickVelocity = -2f;

        public static Vector3 ComputeVelocity(Vector3 currentVelocity, Vector3 desiredDirection, bool isGrounded, bool isCrouching, bool groundConstraintEnabled, bool overrideActive, float deltaTime, MotorSettings settings, JumpController jump, out Vector3 desiredVelocity, out bool fromStick, out bool jumped)
        {
            var locomotion = settings.Locomotion;
            var maxSpeed = isCrouching ? settings.Crouch.MaxSpeed : locomotion.MaxSpeed;
            desiredVelocity = desiredDirection * maxSpeed;
            fromStick = false;
            jumped = false;

            if (overrideActive)
            {
                return currentVelocity;
            }

            // 入力が無いときの減速は摩擦だけに任せる。空中でも入力が無ければ運動量を奪わないため
            var hasInput = desiredVelocity.sqrMagnitude > 0f;
            float acceleration;
            float friction;
            if (isGrounded)
            {
                acceleration = hasInput ? locomotion.Acceleration : locomotion.BrakingDeceleration;
                friction = hasInput ? 0f : locomotion.GroundFriction;
            }
            else
            {
                acceleration = hasInput ? locomotion.Acceleration * locomotion.AirControl : 0f;
                friction = hasInput ? 0f : locomotion.AirFriction;
            }

            var planar = MotorMath.StepPlanarVelocity(new Vector3(currentVelocity.x, 0f, currentVelocity.z), desiredVelocity, acceleration, friction, deltaTime);

            float vertical;
            if (jump.TryTakeJumpImpulse(settings.Jump, out var jumpImpulse))
            {
                vertical = jumpImpulse;
                jumped = true;
            }
            else if (isGrounded && groundConstraintEnabled)
            {
                vertical = GroundStickVelocity;
                fromStick = true;
            }
            else
            {
                vertical = MotorMath.StepFallSpeed(currentVelocity.y, settings.Gravity, settings.MaxFallSpeed, deltaTime);
            }

            return new Vector3(planar.x, vertical, planar.z);
        }
    }
}
