using UnityEngine;

namespace UnityKits.Movement.Physics
{
    internal sealed class MovementSurface
    {
        private readonly Collider _collider;
        private readonly GameObject _gameObject;
        private readonly CharacterMotor _motor;
        private readonly SlopeLimitOverride _slopeOverride;

        public MovementSurface(Collider collider)
        {
            _collider = collider;
            if (collider != null)
            {
                _gameObject = collider.gameObject;
                _gameObject.TryGetComponent(out _motor);
                _gameObject.TryGetComponent(out _slopeOverride);
            }
        }

        public GameObject GameObject => _gameObject;

        public CharacterMotor Motor => _motor;

        public float? SlopeLimitOverrideDegrees => _slopeOverride != null ? _slopeOverride.SlopeLimitDegrees : null;

        public bool TryGetPlatformPose(out Vector3 position, out Quaternion rotation)
        {
            var body = _collider != null ? _collider.attachedRigidbody : null;
            if (body == null)
            {
                position = default;
                rotation = Quaternion.identity;
                return false;
            }

            position = body.position;
            rotation = body.rotation;
            return true;
        }

        public bool HasDynamicBody
        {
            get
            {
                var body = _collider != null ? _collider.attachedRigidbody : null;
                return body != null && !body.isKinematic;
            }
        }

        public float BodyMass
        {
            get
            {
                var body = _collider != null ? _collider.attachedRigidbody : null;
                return body != null ? body.mass : 0f;
            }
        }

        public Vector3 GetPointVelocity(Vector3 worldPoint)
        {
            var body = _collider != null ? _collider.attachedRigidbody : null;
            return body != null ? body.GetPointVelocity(worldPoint) : Vector3.zero;
        }

        public void ApplyImpulseAtPoint(Vector3 impulse, Vector3 worldPoint)
        {
            var body = _collider != null ? _collider.attachedRigidbody : null;
            if (body != null)
            {
                body.AddForceAtPosition(impulse, worldPoint, ForceMode.Impulse);
            }
        }

        public void ApplyForce(Vector3 force)
        {
            var body = _collider != null ? _collider.attachedRigidbody : null;
            if (body != null)
            {
                body.AddForce(force, ForceMode.Force);
            }
        }
    }
}
