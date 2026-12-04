using Box3D;
using Box3D.Hybrid;
using UnityEngine;
using UnityKits.Movement.Physics;

namespace UnityKits.Movement.Box3D
{
    internal sealed class Box3DSurface : IMovementSurface
    {
        public static readonly Box3DSurface Anonymous = new Box3DSurface();

        private readonly GameObject _gameObject;
        private readonly CharacterMotor _motor;
        private readonly SlopeLimitOverride _slopeOverride;
        private readonly Box3DBody _bodyComponent;
        private readonly Body _body;

        private Box3DSurface() { }

        public Box3DSurface(CharacterMotor motor)
        {
            _motor = motor;
            if (motor != null)
            {
                _gameObject = motor.gameObject;
                _gameObject.TryGetComponent(out _slopeOverride);
            }
        }

        public Box3DSurface(Box3DShape shape)
        {
            if (shape != null)
            {
                _gameObject = shape.gameObject;
                _gameObject.TryGetComponent(out _motor);
                _gameObject.TryGetComponent(out _slopeOverride);
                _bodyComponent = shape.AttachedBody;
                if (_bodyComponent != null)
                {
                    _body = _bodyComponent.Body;
                }
            }
        }

        public Box3DSurface(Box3DBody body)
        {
            if (body != null)
            {
                _gameObject = body.gameObject;
                _gameObject.TryGetComponent(out _motor);
                _gameObject.TryGetComponent(out _slopeOverride);
                _bodyComponent = body;
                _body = body.Body;
            }
        }

        public GameObject GameObject => _gameObject;

        public CharacterMotor Motor => _motor;

        public float? SlopeLimitOverrideDegrees => _slopeOverride != null ? _slopeOverride.SlopeLimitDegrees : null;

        public bool TryGetPlatformPose(out Vector3 position, out Quaternion rotation)
        {
            if (_bodyComponent != null && (_bodyComponent.BodyType == Box3DBodyType.Kinematic || _bodyComponent.BodyType == Box3DBodyType.Dynamic) && _body.IsValid)
            {
                position = _body.Position;
                rotation = _body.Rotation;
                return true;
            }

            if (_motor != null)
            {
                position = _motor.Position;
                rotation = _motor.Rotation;
                return true;
            }

            position = default;
            rotation = Quaternion.identity;
            return false;
        }

        public bool HasDynamicBody => _bodyComponent != null && _bodyComponent.BodyType == Box3DBodyType.Dynamic && _body.IsValid;

        public float BodyMass => HasDynamicBody ? _body.GetMass() : 0f;

        public Vector3 GetPointVelocity(Vector3 worldPoint)
        {
            return _body.IsValid ? (Vector3)_body.GetWorldPointVelocity(worldPoint) : Vector3.zero;
        }

        public void ApplyImpulseAtPoint(Vector3 impulse, Vector3 worldPoint)
        {
            if (_body.IsValid)
            {
                _body.ApplyLinearImpulse(impulse, worldPoint, true);
            }
        }

        public void ApplyForce(Vector3 force)
        {
            if (_body.IsValid)
            {
                _body.ApplyForceToCenter(force, false);
            }
        }
    }
}
