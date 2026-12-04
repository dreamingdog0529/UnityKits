using UnityEngine;
using UnityKits.Movement.Physics;

namespace UnityKits.Movement
{
    internal static class MotorMath
    {
        private const float MinDirectionDistance = 0.0001f;

        public static Vector3 StepPlanarVelocity(Vector3 current, Vector3 desired, float acceleration, float friction, float deltaTime)
        {
            if (friction > 0f)
            {
                current *= Mathf.Exp(-friction * deltaTime);
            }

            var delta = desired - current;
            var maxDelta = acceleration * deltaTime;
            if (delta.sqrMagnitude <= maxDelta * maxDelta)
            {
                return desired;
            }

            return current + delta.normalized * maxDelta;
        }

        public static float StepFallSpeed(float verticalVelocity, float gravity, float maxFallSpeed, float deltaTime)
        {
            var next = verticalVelocity + gravity * deltaTime;
            return Mathf.Max(next, -maxFallSpeed);
        }

        public static float SlopeLimitCos(float slopeLimitDegrees)
        {
            return Mathf.Cos(slopeLimitDegrees * Mathf.Deg2Rad);
        }

        public static bool IsWithinSlopeLimit(Vector3 normal, float slopeLimitCos)
        {
            var length = normal.magnitude;

            // 長さを持たない法線は角度0として扱う。Vector3.Angle の戻り値と揃えるため
            if (length <= MinDirectionDistance)
            {
                return true;
            }

            return normal.y / length >= slopeLimitCos;
        }

        public static float EffectiveSlopeLimitCos(IMovementSurface surface, MotorSettings settings)
        {
            var overrideDegrees = surface?.SlopeLimitOverrideDegrees;
            return overrideDegrees.HasValue ? SlopeLimitCos(overrideDegrees.Value) : settings.SlopeLimitCos;
        }

        public static bool IsWithinSlopeLimit(IMovementSurface surface, Vector3 normal, MotorSettings settings)
        {
            return IsWithinSlopeLimit(normal, EffectiveSlopeLimitCos(surface, settings));
        }

        public static float CutJumpRise(float verticalVelocity, float releaseScale)
        {
            return verticalVelocity > 0f ? verticalVelocity * releaseScale : verticalVelocity;
        }

        public static Vector3 ExplosionDeltaVelocity(Vector3 position, Vector3 origin, float force, float radius, float mass)
        {
            var offset = position - origin;
            var distance = offset.magnitude;
            if (distance >= radius)
            {
                return Vector3.zero;
            }

            var direction = distance > MinDirectionDistance ? offset / distance : Vector3.up;
            return direction * (force * (1f - distance / radius) / mass);
        }
    }
}
