using UnityEngine;

namespace UnityKits.Movement
{
    // 移動まわりの純粋計算。状態を持たないので EditMode テストでそのまま検証できる。
    internal static class MotorMath
    {
        // 方向を取り出せるとみなす最小の距離。これ以下は中心とみなして真上にする。
        private const float MinDirectionDistance = 0.0001f;

        // 摩擦で減衰させてから、目標速度へ加速度の範囲で近づける。行き過ぎはしない。
        public static Vector3 StepPlanarVelocity(
            Vector3 current,
            Vector3 desired,
            float acceleration,
            float friction,
            float deltaTime
        )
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

        // 重力を積算し、最大落下速度で頭打ちにする。
        public static float StepFallSpeed(
            float verticalVelocity,
            float gravity,
            float maxFallSpeed,
            float deltaTime
        )
        {
            var next = verticalVelocity + gravity * deltaTime;
            return Mathf.Max(next, -maxFallSpeed);
        }

        // ジャンプ離し時の上昇カット。落下中はそのまま。
        public static float CutJumpRise(float verticalVelocity, float releaseScale)
        {
            return verticalVelocity > 0f ? verticalVelocity * releaseScale : verticalVelocity;
        }

        // 爆発のような点源から受ける速度変化。中心では真上、範囲の外では0。
        // 中心に近いほど強く、質量で割る。
        public static Vector3 ExplosionDeltaVelocity(
            Vector3 position,
            Vector3 origin,
            float force,
            float radius,
            float mass
        )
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
