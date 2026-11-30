using UnityEngine;

namespace UnityKits.Movement
{
    // 押す側と押される側の質量比で速度を分け合う、物理相互作用の計算。
    internal static class PhysicsPusher
    {
        // 押す側の水平速度のうち、相手へ渡るぶんを返す。鉛直成分は渡さない。
        public static Vector3 DeltaVelocityForPush(
            Vector3 pusherVelocity,
            float pusherMass,
            float targetMass
        )
        {
            var planar = new Vector3(pusherVelocity.x, 0f, pusherVelocity.z);
            return planar * (pusherMass / (pusherMass + targetMass));
        }
    }
}
