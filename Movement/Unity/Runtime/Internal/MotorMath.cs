using Unity.Mathematics;
using UnityEngine;
using UnityKits.Movement.Core;

namespace UnityKits.Movement
{
    internal static class MotorMath
    {
        public static Vector3 StepPlanarVelocity(
            Vector3 current,
            Vector3 desired,
            float acceleration,
            float friction,
            float deltaTime
        )
        {
            float3 cur = current;
            float3 des = desired;
            MotorMathBurst.StepPlanarVelocity(in cur, in des, acceleration, friction, deltaTime, out var result);
            return result;
        }

        public static float StepFallSpeed(float verticalVelocity, float gravity, float maxFallSpeed, float deltaTime)
        {
            return MotorMathBurst.StepFallSpeed(verticalVelocity, gravity, maxFallSpeed, deltaTime);
        }

        public static float SlopeLimitCos(float slopeLimitDegrees)
        {
            return MotorMathBurst.SlopeLimitCos(slopeLimitDegrees);
        }

        public static bool IsWithinSlopeLimit(Vector3 normal, float slopeLimitCos)
        {
            float3 n = normal;
            return MotorMathBurst.IsWithinSlopeLimit(in n, slopeLimitCos);
        }

        public static float EffectiveSlopeLimitCos(MovementSurface surface, MotorSettings settings)
        {
            var overrideDegrees = surface?.SlopeLimitOverrideDegrees;
            return overrideDegrees.HasValue ? SlopeLimitCos(overrideDegrees.Value) : settings.SlopeLimitCos;
        }

        public static bool IsWithinSlopeLimit(MovementSurface surface, Vector3 normal, MotorSettings settings)
        {
            return IsWithinSlopeLimit(normal, EffectiveSlopeLimitCos(surface, settings));
        }

        public static float CutJumpRise(float verticalVelocity, float releaseScale)
        {
            return MotorMathBurst.CutJumpRise(verticalVelocity, releaseScale);
        }

        public static Vector3 ExplosionDeltaVelocity(
            Vector3 position,
            Vector3 origin,
            float force,
            float radius,
            float mass
        )
        {
            float3 pos = position;
            float3 orig = origin;
            MotorMathBurst.ExplosionDeltaVelocity(in pos, in orig, force, radius, mass, out var result);
            return result;
        }
    }
}
