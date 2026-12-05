using UnityEngine;

namespace UnityKits.Movement
{
    internal static class LocomotionController
    {
        private const float DynamicPlanarStopThreshold = 0.001f;

        public static void ComputeVelocities(MotorRuntimeState state, bool isCrouching, bool groundConstraintEnabled, bool overrideActive, float deltaTime, MotorSettings settings, JumpController jump, out Vector3 desiredVelocity, out bool jumped)
        {
            var locomotion = settings.Locomotion;
            var maxSpeed = isCrouching ? settings.Crouch.MaxSpeed : locomotion.MaxSpeed;
            desiredVelocity = state.DesiredDirection * maxSpeed;
            jumped = false;

            if (overrideActive)
            {
                return;
            }

            // 入力が無いときの減速は摩擦だけに任せる。空中でも入力が無ければ運動量を奪わないため
            var hasInput = desiredVelocity.sqrMagnitude > 0f;
            float acceleration;
            float friction;
            if (state.IsGrounded)
            {
                acceleration = hasInput ? locomotion.Acceleration : locomotion.BrakingDeceleration;
                friction = hasInput ? 0f : locomotion.GroundFriction;
            }
            else
            {
                acceleration = hasInput ? locomotion.Acceleration * locomotion.AirControl : 0f;
                friction = hasInput ? 0f : locomotion.AirFriction;
            }

            var currentKinematicPlanar = new Vector3(state.KinematicVelocity.x, 0f, state.KinematicVelocity.z);
            var nextKinematicPlanar = MotorMath.StepPlanarVelocity(currentKinematicPlanar, desiredVelocity, acceleration, friction, deltaTime);
            state.KinematicVelocity = new Vector3(nextKinematicPlanar.x, 0f, nextKinematicPlanar.z);

            // 接地継続中は水平の DynamicVelocity を地面摩擦で指数減衰させる
            var dynamicPlanar = new Vector3(state.DynamicVelocity.x, 0f, state.DynamicVelocity.z);
            if (state.IsGrounded && dynamicPlanar.sqrMagnitude > 0f)
            {
                if (locomotion.GroundFriction > 0f)
                {
                    dynamicPlanar *= Mathf.Exp(-locomotion.GroundFriction * deltaTime);
                }

                if (dynamicPlanar.magnitude < DynamicPlanarStopThreshold)
                {
                    dynamicPlanar = Vector3.zero;
                }
            }
            else if (!state.IsGrounded && locomotion.AirFriction > 0f && dynamicPlanar.sqrMagnitude > 0f)
            {
                dynamicPlanar *= Mathf.Exp(-locomotion.AirFriction * deltaTime);
                if (dynamicPlanar.magnitude < DynamicPlanarStopThreshold)
                {
                    dynamicPlanar = Vector3.zero;
                }
            }

            float vertical;
            if (jump.TryTakeJumpImpulse(settings.Jump, out var jumpImpulse))
            {
                vertical = jumpImpulse;
                jumped = true;
            }
            else if (state.IsGrounded && groundConstraintEnabled && !state.JumpAscending)
            {
                vertical = 0f;
            }
            else
            {
                vertical = MotorMath.StepFallSpeed(state.DynamicVelocity.y, settings.Gravity, settings.MaxFallSpeed, deltaTime);
            }

            state.DynamicVelocity = new Vector3(dynamicPlanar.x, vertical, dynamicPlanar.z);
        }
    }
}
