using System;
using UnityEngine;

namespace UnityKits.Movement.Physics
{
    public readonly struct MovementBackendContext
    {
        public MovementBackendContext(CharacterMotor motor)
        {
            Motor = motor;
            GameObject = motor != null ? motor.gameObject : null;
        }

        public CharacterMotor Motor { get; }

        public GameObject GameObject { get; }

        public bool IsIgnored(GameObject target)
        {
            return Motor != null && Motor.IsIgnoringCollision(target);
        }
    }

    public readonly struct MovementQueryFilter
    {
        public MovementQueryFilter(LayerMask collisionLayers)
        {
            CollisionLayers = collisionLayers;
        }

        public LayerMask CollisionLayers { get; }
    }

    public readonly struct MovementHit
    {
        public MovementHit(Vector3 point, Vector3 normal, float distance, IMovementSurface surface)
        {
            Point = point;
            Normal = normal;
            Distance = distance;
            Surface = surface;
        }

        public Vector3 Point { get; }

        public Vector3 Normal { get; }

        public float Distance { get; }

        public IMovementSurface Surface { get; }
    }

    public interface IMovementSurface
    {
        GameObject GameObject { get; }

        CharacterMotor Motor { get; }

        float? SlopeLimitOverrideDegrees { get; }

        bool TryGetPlatformPose(out Vector3 position, out Quaternion rotation);

        bool HasDynamicBody { get; }

        float BodyMass { get; }

        Vector3 GetPointVelocity(Vector3 worldPoint);

        void ApplyImpulseAtPoint(Vector3 impulse, Vector3 worldPoint);

        void ApplyForce(Vector3 force);
    }

    public interface IMovementBackend : IDisposable
    {
        int CastCapsule(Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits);

        int CastSphere(Vector3 center, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits);

        int CastRay(Vector3 origin, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits);

        int OverlapCapsule(Vector3 top, Vector3 bottom, float radius, MovementQueryFilter filter, Span<IMovementSurface> surfaces);

        void AttachPresence(Vector3 position, Quaternion rotation, float radius, float height);

        void SyncPose(Vector3 position, Quaternion rotation, float height);

        void DetachPresence();
    }
}
