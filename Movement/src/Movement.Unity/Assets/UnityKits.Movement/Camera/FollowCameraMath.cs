using UnityEngine;

namespace UnityKits.Movement.Camera
{
    public static class FollowCameraMath
    {
        public const float MinDistance = 2f;
        public const float MaxDistance = 10f;
        public const float MinPitchDegrees = -80f;
        public const float MaxPitchDegrees = 80f;

        public const float MinCollisionDistance = 0.1f;

        public static float ClampDistance(float distance)
        {
            return Mathf.Clamp(distance, MinDistance, MaxDistance);
        }

        public static float ClampPitch(float pitchDegrees)
        {
            return Mathf.Clamp(pitchDegrees, MinPitchDegrees, MaxPitchDegrees);
        }

        public static float ResolveDistance(float desiredDistance, float hitDistance, float margin)
        {
            return Mathf.Clamp(hitDistance - margin, MinCollisionDistance, desiredDistance);
        }

        public static Vector3 Offset(float yawDegrees, float pitchDegrees, float distance)
        {
            var rotation = Quaternion.Euler(ClampPitch(pitchDegrees), yawDegrees, 0f);
            return rotation * new Vector3(0f, 0f, -ClampDistance(distance));
        }
    }
}
