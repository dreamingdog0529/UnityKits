using Box3D;
using Box3D.Hybrid;
using UnityEngine;

namespace UnityKits.Movement.Box3D
{
    // Box3D の面。解決した GameObject と剛体コンポーネントを抱え、
    // 中核が使う素性と剛体操作を提供する。
    internal sealed class Box3DSurface : IMotorSurface
    {
        // 素性の無い面（生 API だけで作られた形状など）の共有インスタンス。
        public static readonly Box3DSurface Anonymous = new Box3DSurface();

        private readonly GameObject _gameObject;
        private readonly Collider _collider;
        private readonly CharacterMotor _otherMotor;
        private readonly Box3DBody _bodyComponent;
        private readonly Body _body;
        private IPlatformBody _platform;

        private Box3DSurface() { }

        // プレゼンス形状の面。所有モーターそのものとして扱う。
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

        // 形状コンポーネントから解決した面。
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

        // 剛体コンポーネントから解決した面。
        public Box3DSurface(Box3DBody body)
        {
            _gameObject = body.gameObject;
            _collider = _gameObject.GetComponent<Collider>();
            _bodyComponent = body;
            _body = body.Body;
        }

        public Collider Collider => _collider;

        // 素性として解決した GameObject。素性の無い面では null。
        public GameObject ResolvedGameObject => _gameObject;

        public CharacterMotor OtherMotor =>
            _otherMotor != null ? _otherMotor
            : _gameObject != null ? _gameObject.GetComponent<CharacterMotor>()
            : null;

        public float GetSlopeLimitDegrees(MotorSettings settings)
        {
            return GroundProbe.EffectiveLimit(_gameObject, settings);
        }

        public IPlatformBody Platform
        {
            get
            {
                if (_platform != null)
                {
                    return _platform;
                }

                if (
                    _bodyComponent != null
                    && (
                        _bodyComponent.BodyType == Box3DBodyType.Kinematic
                        || _bodyComponent.BodyType == Box3DBodyType.Dynamic
                    )
                )
                {
                    _platform = new Box3DPlatformBody(_body);
                }

                return _platform;
            }
        }

        public bool HasDynamicBody =>
            _bodyComponent != null && _bodyComponent.BodyType == Box3DBodyType.Dynamic;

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

    // Box3D の台。ネイティブ剛体の姿勢だけを見る。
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
