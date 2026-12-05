using UnityEngine;

namespace UnityKits.Movement.Physics
{
    internal readonly struct MovementQueryFilter
    {
        public MovementQueryFilter(LayerMask collisionLayers)
        {
            CollisionLayers = collisionLayers;
        }

        public LayerMask CollisionLayers { get; }
    }

    internal readonly struct MovementHit
    {
        public MovementHit(Vector3 point, Vector3 normal, float distance, MovementSurface surface)
        {
            Point = point;
            Normal = normal;
            Distance = distance;
            Surface = surface;
        }

        public Vector3 Point { get; }

        public Vector3 Normal { get; }

        public float Distance { get; }

        public MovementSurface Surface { get; }
    }
}
