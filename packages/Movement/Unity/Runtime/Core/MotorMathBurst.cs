using Unity.Burst;
using Unity.Mathematics;

namespace UnityKits.Movement
{
    [BurstCompile]
    public static class MotorMathBurst
    {
        private const float MinDirectionDistance = 0.0001f;
        private const float DynamicPlanarStopThreshold = 0.001f;
        private const float CosBoundaryEpsilon = 1e-7f;

        [BurstCompile]
        public static void StepPlanarVelocity(
            in float3 current,
            in float3 desired,
            float acceleration,
            float friction,
            float deltaTime,
            out float3 result
        )
        {
            if (
                !math.isfinite(deltaTime)
                || deltaTime <= 0f
                || !math.isfinite(acceleration)
                || !math.isfinite(friction)
                || !math.all(math.isfinite(current))
                || !math.all(math.isfinite(desired))
            )
            {
                result = math.all(math.isfinite(current)) ? current : float3.zero;
                return;
            }

            var cur = current;
            if (friction > 0f)
            {
                cur *= math.exp(-friction * deltaTime);
            }

            var delta = desired - cur;
            var maxDelta = math.max(0f, acceleration) * deltaTime;
            var deltaSq = math.lengthsq(delta);
            if (deltaSq <= maxDelta * maxDelta)
            {
                result = desired;
                return;
            }

            result = cur + (delta * math.rsqrt(deltaSq)) * maxDelta;
        }

        [BurstCompile]
        public static float StepFallSpeed(float verticalVelocity, float gravity, float maxFallSpeed, float deltaTime)
        {
            var next = verticalVelocity + gravity * deltaTime;
            return math.max(next, -maxFallSpeed);
        }

        [BurstCompile(FloatPrecision = FloatPrecision.Standard, FloatMode = FloatMode.Strict)]
        public static float SlopeLimitCos(float slopeLimitDegrees)
        {
            const float Deg2Rad = math.PI / 180f;
            return (float)math.cos((double)(slopeLimitDegrees * Deg2Rad));
        }

        [BurstCompile(FloatPrecision = FloatPrecision.Standard, FloatMode = FloatMode.Strict)]
        public static bool IsWithinSlopeLimit(in float3 normal, float slopeLimitCos)
        {
            var length = math.length(normal);
            if (length <= MinDirectionDistance)
            {
                return true;
            }

            return normal.y / length + CosBoundaryEpsilon >= slopeLimitCos;
        }

        [BurstCompile]
        public static float CutJumpRise(float verticalVelocity, float releaseScale)
        {
            return verticalVelocity > 0f ? verticalVelocity * releaseScale : verticalVelocity;
        }

        [BurstCompile]
        public static void ExplosionDeltaVelocity(
            in float3 position,
            in float3 origin,
            float force,
            float radius,
            float mass,
            out float3 result
        )
        {
            if (
                !math.isfinite(radius)
                || radius <= 0f
                || !math.isfinite(mass)
                || mass <= 0f
                || !math.isfinite(force)
                || !math.all(math.isfinite(position))
                || !math.all(math.isfinite(origin))
            )
            {
                result = float3.zero;
                return;
            }

            var offset = position - origin;
            var distance = math.length(offset);
            if (distance >= radius)
            {
                result = float3.zero;
                return;
            }

            var direction = distance > MinDirectionDistance ? offset / distance : new float3(0f, 1f, 0f);
            result = direction * (force * (1f - distance / radius) / mass);
        }

        [BurstCompile]
        public static void DeltaVelocityForPush(
            in float3 pusherVelocity,
            float pusherMass,
            float targetMass,
            out float3 result
        )
        {
            var totalMass = pusherMass + targetMass;
            if (
                !math.isfinite(totalMass)
                || totalMass <= 0f
                || !math.isfinite(pusherMass)
                || pusherMass <= 0f
                || !math.isfinite(targetMass)
                || targetMass < 0f
                || !math.all(math.isfinite(pusherVelocity))
            )
            {
                result = float3.zero;
                return;
            }

            var planar = new float3(pusherVelocity.x, 0f, pusherVelocity.z);
            result = planar * (pusherMass / totalMass);
        }

        [BurstCompile]
        public static void ComputePlatformCarry(
            in float3 characterPosition,
            in float3 previousPlatformPosition,
            in quaternion previousPlatformRotation,
            in float3 currentPlatformPosition,
            in quaternion currentPlatformRotation,
            float dt,
            bool followMovement,
            bool followRotation,
            out float3 carriedPosition,
            out float yawDeltaDegrees,
            out float3 pointVelocity
        )
        {
            var invPrev = math.inverse(previousPlatformRotation);
            var rotationDelta = math.mul(currentPlatformRotation, invPrev);

            if (followMovement)
            {
                var localAnchor = math.rotate(invPrev, characterPosition - previousPlatformPosition);
                var targetPosition = currentPlatformPosition + math.rotate(currentPlatformRotation, localAnchor);
                var linearDelta = currentPlatformPosition - previousPlatformPosition;
                ToAngleAxisRadians(rotationDelta, out var angleRadians, out var axis);
                var angularVelocity = dt > 0f ? axis * (angleRadians / dt) : float3.zero;
                pointVelocity =
                    dt > 0f
                        ? linearDelta / dt + math.cross(angularVelocity, targetPosition - currentPlatformPosition)
                        : float3.zero;
                carriedPosition = targetPosition;
            }
            else
            {
                pointVelocity = float3.zero;
                carriedPosition = characterPosition;
            }

            if (followRotation)
            {
                var forward = math.rotate(rotationDelta, new float3(0f, 0f, 1f));
                yawDeltaDegrees = math.degrees(math.atan2(forward.x, forward.z));
            }
            else
            {
                yawDeltaDegrees = 0f;
            }
        }

        [BurstCompile]
        public static void StepLocomotionVelocities(
            in float3 desiredDirection,
            ref float3 kinematicVelocity,
            ref float3 dynamicVelocity,
            bool isGrounded,
            bool isCrouching,
            bool groundConstraintEnabled,
            bool jumpAscending,
            bool overrideActive,
            bool hasJumpImpulse,
            float jumpImpulse,
            float deltaTime,
            in LocomotionBlob locomotion,
            float crouchMaxSpeed,
            float gravity,
            float maxFallSpeed,
            out float3 desiredVelocity
        )
        {
            var maxSpeed = isCrouching ? crouchMaxSpeed : locomotion.MaxSpeed;
            desiredVelocity = desiredDirection * maxSpeed;

            if (overrideActive)
            {
                return;
            }

            var hasInput = math.lengthsq(desiredVelocity) > 0f;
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

            var currentKinematicPlanar = new float3(kinematicVelocity.x, 0f, kinematicVelocity.z);
            StepPlanarVelocity(
                in currentKinematicPlanar,
                in desiredVelocity,
                acceleration,
                friction,
                deltaTime,
                out var nextKinematicPlanar
            );
            kinematicVelocity = new float3(nextKinematicPlanar.x, 0f, nextKinematicPlanar.z);

            var dynamicPlanar = new float3(dynamicVelocity.x, 0f, dynamicVelocity.z);
            var dynamicPlanarSq = math.lengthsq(dynamicPlanar);
            if (isGrounded && dynamicPlanarSq > 0f)
            {
                if (locomotion.GroundFriction > 0f)
                {
                    dynamicPlanar *= math.exp(-locomotion.GroundFriction * deltaTime);
                }

                if (math.lengthsq(dynamicPlanar) < DynamicPlanarStopThreshold * DynamicPlanarStopThreshold)
                {
                    dynamicPlanar = float3.zero;
                }
            }
            else if (!isGrounded && locomotion.AirFriction > 0f && dynamicPlanarSq > 0f)
            {
                dynamicPlanar *= math.exp(-locomotion.AirFriction * deltaTime);
                if (math.lengthsq(dynamicPlanar) < DynamicPlanarStopThreshold * DynamicPlanarStopThreshold)
                {
                    dynamicPlanar = float3.zero;
                }
            }

            float vertical;
            if (hasJumpImpulse)
            {
                vertical = jumpImpulse;
            }
            else if (isGrounded && groundConstraintEnabled && !jumpAscending)
            {
                vertical = 0f;
            }
            else
            {
                vertical = StepFallSpeed(dynamicVelocity.y, gravity, maxFallSpeed, deltaTime);
            }

            dynamicVelocity = new float3(dynamicPlanar.x, vertical, dynamicPlanar.z);
        }

        [BurstCompile]
        public static bool DecideGrounding(bool probeGrounded, bool wasGrounded, bool jumpAscending, float velocityY)
        {
            return probeGrounded;
        }

        private static void ToAngleAxisRadians(quaternion q, out float angleRadians, out float3 axis)
        {
            var v = q.value;
            var lenSq = math.dot(v, v);
            if (lenSq <= 1e-12f)
            {
                angleRadians = 0f;
                axis = new float3(1f, 0f, 0f);
                return;
            }

            v *= math.rsqrt(lenSq);
            if (v.w < 0f)
            {
                v = -v;
            }

            var w = math.clamp(v.w, -1f, 1f);
            angleRadians = 2f * math.acos(w);
            var sinHalfSq = 1f - w * w;
            if (sinHalfSq <= 1e-8f)
            {
                axis = new float3(1f, 0f, 0f);
            }
            else
            {
                axis = new float3(v.x, v.y, v.z) * math.rsqrt(sinHalfSq);
            }
        }
    }
}
