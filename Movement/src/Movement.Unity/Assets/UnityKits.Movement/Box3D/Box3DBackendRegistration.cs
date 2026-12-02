using System;
using Box3D.Hybrid;
using UnityEngine;
using Box3DWorld = Box3D.Hybrid.Box3DWorld;

namespace UnityKits.Movement.Box3D
{
    internal static class Box3DBackendRegistration
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            MovementBackendProvider.RegisterBox3D(CreateBackend);
        }

        private static IMovementBackend CreateBackend(CharacterMotor motor)
        {
            var world = Box3DWorld.Instance;
            if (world == null || !world.World.IsValid)
            {
                throw new InvalidOperationException("MotorSettings.Backend is Box3D, but no valid Box3DWorld is available");
            }

            return new Box3DMovementBackend(world.World, motor, motor.IgnoredColliders);
        }
    }
}
