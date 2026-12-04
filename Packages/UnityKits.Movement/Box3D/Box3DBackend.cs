using System;
using UnityEngine;
using UnityKits.Movement.Physics;
using Box3DWorld = Box3D.Hybrid.Box3DWorld;

namespace UnityKits.Movement.Box3D
{
    public static class Box3DBackend
    {
        public const string Id = "Box3D";

        public static void UseAsDefault()
        {
            EnsureRegistered();
            MovementBackends.DefaultId = Id;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterOnLoad()
        {
            EnsureRegistered();
        }

        internal static void EnsureRegistered()
        {
            if (!MovementBackends.IsRegistered(Id))
            {
                MovementBackends.Register(Id, CreateBackend);
            }
        }

        private static IMovementBackend CreateBackend(MovementBackendContext context)
        {
            var world = Box3DWorld.Instance;
            if (world == null || !world.World.IsValid)
            {
                throw new InvalidOperationException("Box3D backend was requested, but no valid Box3DWorld is available.");
            }

            return new Box3DMovementBackend(world.World, context);
        }
    }
}
