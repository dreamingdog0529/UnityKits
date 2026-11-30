using UnityEngine;

namespace UnityKits.Movement.Camera
{
    // フォローカメラの距離・角度のクランプと、注視点からのオフセット計算。
    public static class FollowCameraMath
    {
        public const float MinDistance = 2f;
        public const float MaxDistance = 10f;
        public const float MinPitchDegrees = -80f;
        public const float MaxPitchDegrees = 80f;

        // 衝突で寄せた距離の下限。これより対象へ近づけない。
        public const float MinCollisionDistance = 0.1f;

        public static float ClampDistance(float distance)
        {
            return Mathf.Clamp(distance, MinDistance, MaxDistance);
        }

        public static float ClampPitch(float pitchDegrees)
        {
            return Mathf.Clamp(pitchDegrees, MinPitchDegrees, MaxPitchDegrees);
        }

        // 衝突した位置から余白ぶん手前に寄せた距離。望む距離より遠くはならず、
        // 対象へのめり込みを避ける下限も持つ。
        public static float ResolveDistance(float desiredDistance, float hitDistance, float margin)
        {
            return Mathf.Clamp(hitDistance - margin, MinCollisionDistance, desiredDistance);
        }

        // 注視点からカメラ位置へのオフセット。
        // ピッチを ±80 度までに制限し、真上・真下で LookAt が壊れないようにする。
        public static Vector3 Offset(float yawDegrees, float pitchDegrees, float distance)
        {
            var rotation = Quaternion.Euler(ClampPitch(pitchDegrees), yawDegrees, 0f);
            return rotation * new Vector3(0f, 0f, -ClampDistance(distance));
        }
    }
}
