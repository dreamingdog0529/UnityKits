using Unity.Mathematics;
using UnityEngine;
using UnityKits.Movement.Core;

namespace UnityKits.Movement
{
    internal static class LocomotionController
    {
        public static void ComputeVelocities(
            MotorRuntimeState state,
            bool isCrouching,
            bool groundConstraintEnabled,
            bool overrideActive,
            float deltaTime,
            MotorSettings settings,
            JumpController jump,
            out Vector3 desiredVelocity,
            out bool jumped
        )
        {
            var locomotion = settings.Locomotion;
            var locomotionBlob = new LocomotionBlob
            {
                MaxSpeed = locomotion.MaxSpeed,
                Acceleration = locomotion.Acceleration,
                GroundFriction = locomotion.GroundFriction,
                BrakingDeceleration = locomotion.BrakingDeceleration,
                AirControl = locomotion.AirControl,
                AirFriction = locomotion.AirFriction,
            };

            jumped = false;
            var hasJumpImpulse = false;
            var jumpImpulse = 0f;
            if (!overrideActive && jump.TryTakeJumpImpulse(settings.Jump, out jumpImpulse))
            {
                hasJumpImpulse = true;
                jumped = true;
            }

            float3 desiredDir = state.DesiredDirection;
            float3 kinematic = state.KinematicVelocity;
            float3 dynamic = state.DynamicVelocity;

            MotorMathBurst.StepLocomotionVelocities(
                in desiredDir,
                ref kinematic,
                ref dynamic,
                state.IsGrounded,
                isCrouching,
                groundConstraintEnabled,
                state.JumpAscending,
                overrideActive,
                hasJumpImpulse,
                jumpImpulse,
                deltaTime,
                in locomotionBlob,
                settings.Crouch.MaxSpeed,
                settings.Gravity,
                settings.MaxFallSpeed,
                out var desiredOut
            );

            state.KinematicVelocity = kinematic;
            state.DynamicVelocity = dynamic;
            desiredVelocity = desiredOut;
        }
    }
}
