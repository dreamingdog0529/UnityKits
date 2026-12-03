using UnityEngine;

namespace UnityKits.Movement
{
    internal interface IMovementBackend
    {
        int CastCapsule(Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance, MotorSettings settings, MotorHit[] hits);
        int CastSphere(Vector3 center, float radius, Vector3 direction, float distance, MotorSettings settings, MotorHit[] hits);
        int CastRay(Vector3 origin, Vector3 direction, float distance, MotorSettings settings, MotorHit[] hits);
        int OverlapCapsule(Vector3 top, Vector3 bottom, float radius, MotorSettings settings, IMotorSurface[] surfaces);

        void AttachPresence(Vector3 position, float radius, float capsuleHeight);
        void UpdatePresence(Vector3 position, float capsuleHeight);
        void DetachPresence();
    }

    internal readonly struct MotorHit
    {
        public MotorHit(Vector3 point, Vector3 normal, float distance, IMotorSurface surface)
        {
            Point = point;
            Normal = normal;
            Distance = distance;
            Surface = surface;
        }

        public Vector3 Point { get; }
        public Vector3 Normal { get; }
        public float Distance { get; }
        public IMotorSurface Surface { get; }
    }

    internal interface IMotorSurface
    {
        Collider Collider { get; }
        CharacterMotor OtherMotor { get; }
        float GetSlopeLimitDegrees(MotorSettings settings);
        float GetSlopeLimitCos(MotorSettings settings);
        bool IsWithinSlopeLimit(Vector3 normal, MotorSettings settings);
        IPlatformBody Platform { get; }
        bool HasDynamicBody { get; }
        float BodyMass { get; }
        Vector3 GetPointVelocity(Vector3 point);
        void ApplyImpulseAtPoint(Vector3 impulse, Vector3 point);
        void ApplyForce(Vector3 force);
    }

    internal interface IPlatformBody
    {
        Vector3 Position { get; }
        Quaternion Rotation { get; }
    }
}
