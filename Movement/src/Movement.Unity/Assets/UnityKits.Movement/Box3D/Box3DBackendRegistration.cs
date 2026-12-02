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
            MovementBackendFactory.Register(CreateBackend);
        }

        private static IMovementBackend CreateBackend(CharacterMotor motor)
        {
            var world = Object.FindAnyObjectByType<Box3DWorld>();
            if (world == null || !world.World.IsValid)
            {
                if (Object.FindAnyObjectByType<Box3DBody>(FindObjectsInactive.Include) == null)
                {
                    return null;
                }

                world = Box3DWorld.Instance;
                if (world == null || !world.World.IsValid)
                {
                    return null;
                }
            }

            return new Box3DMovementBackend(world.World, motor, motor.IgnoredColliders);
        }
    }
}
