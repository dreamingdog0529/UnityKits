using Box3D;
using Box3D.Hybrid;
using UnityEngine;

namespace UnityKits.Movement.Box3D
{
    internal sealed class Box3DSurface : IMotorSurface
    {
        public static readonly Box3DSurface Anonymous = new Box3DSurface();

        private readonly GameObject _gameObject;
        private readonly Collider _collider;
        private readonly CharacterMotor _otherMotor;
        private readonly Box3DBody _bodyComponent;
        private readonly Body _body;
        private IPlatformBody _platform;
        private SlopeThresholdCache _slopeThreshold;

        private Box3DSurface() { }

        public Box3DSurface(CharacterMotor motor)
        {
            _gameObject = motor.gameObject;
            _collider = motor.Capsule;
            _otherMotor = motor;
            if (motor.Body != null)
            {
                _platform = new PhysXPlatformBody(motor.Body);
            }
        }

        public Box3DSurface(Box3DShape shape)
        {
            _gameObject = shape.gameObject;
            _collider = _gameObject.GetComponent<Collider>();
            _bodyComponent = shape.AttachedBody;
            if (_bodyComponent != null)
            {
                _body = _bodyComponent.Body;
            }
        }

        public Box3DSurface(Box3DBody body)
        {
            _gameObject = body.gameObject;
            _collider = _gameObject.GetComponent<Collider>();
            _bodyComponent = body;
            _body = body.Body;
        }

        public Collider Collider => _collider;

        public GameObject ResolvedGameObject => _gameObject;

        public CharacterMotor OtherMotor =>
            _otherMotor != null ? _otherMotor
            : _gameObject != null ? _gameObject.GetComponent<CharacterMotor>()
            : null;

        public float GetSlopeLimitDegrees(MotorSettings settings)
        {
            return GroundProbe.EffectiveLimit(_gameObject, settings);
        }

        public float GetSlopeLimitCos(MotorSettings settings)
        {
            return _slopeThreshold.Cos(GetSlopeLimitDegrees(settings));
        }

        public bool IsWithinSlopeLimit(Vector3 normal, MotorSettings settings)
        {
            return MotorMath.IsWithinSlopeLimit(normal, GetSlopeLimitCos(settings));
        }

        public IPlatformBody Platform
        {
            get
            {
                if (_platform != null)
                {
                    return _platform;
                }

                if (_bodyComponent != null && (_bodyComponent.BodyType == Box3DBodyType.Kinematic || _bodyComponent.BodyType == Box3DBodyType.Dynamic))
                {
                    _platform = new Box3DPlatformBody(_body);
                }

                return _platform;
            }
        }

        public bool HasDynamicBody => _bodyComponent != null && _bodyComponent.BodyType == Box3DBodyType.Dynamic;

        public float BodyMass => _body.GetMass();

        public Vector3 GetPointVelocity(Vector3 point)
        {
            return _body.GetWorldPointVelocity(point);
        }

        public void ApplyImpulseAtPoint(Vector3 impulse, Vector3 point)
        {
            _body.ApplyLinearImpulse(impulse, point, true);
        }

        public void ApplyForce(Vector3 force)
        {
            _body.ApplyForceToCenter(force, false);
        }
    }

    internal sealed class Box3DPlatformBody : IPlatformBody
    {
        private readonly Body _body;

        public Box3DPlatformBody(Body body)
        {
            _body = body;
        }

        public Vector3 Position => _body.Position;
        public Quaternion Rotation => _body.Rotation;
    }
}
