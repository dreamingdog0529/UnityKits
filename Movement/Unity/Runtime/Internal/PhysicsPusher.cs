using UnityEngine;

namespace UnityKits.Movement
{
    internal static class PhysicsPusher
    {
        public static Vector3 DeltaVelocityForPush(Vector3 pusherVelocity, float pusherMass, float targetMass)
        {
            var planar = new Vector3(pusherVelocity.x, 0f, pusherVelocity.z);
            return planar * (pusherMass / (pusherMass + targetMass));
        }
    }
}
