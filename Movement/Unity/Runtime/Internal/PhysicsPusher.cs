using Unity.Mathematics;
using UnityEngine;
using UnityKits.Movement.Core;

namespace UnityKits.Movement
{
    internal static class PhysicsPusher
    {
        public static Vector3 DeltaVelocityForPush(Vector3 pusherVelocity, float pusherMass, float targetMass)
        {
            float3 vel = pusherVelocity;
            MotorMathBurst.DeltaVelocityForPush(in vel, pusherMass, targetMass, out var result);
            return result;
        }
    }
}
