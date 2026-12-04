using System;
using UnityEngine;

namespace UnityKits.Movement
{
    [Serializable]
    public sealed class LocomotionSettings
    {
        private const float DefaultMaxSpeed = 5f;
        private const float DefaultAcceleration = 20f;
        private const float DefaultGroundFriction = 8f;
        private const float DefaultBrakingDeceleration = 0f;
        private const float DefaultAirControl = 0.3f;
        private const float DefaultAirFriction = 0f;

        [SerializeField]
        private float _maxSpeed = DefaultMaxSpeed;

        [SerializeField]
        private float _acceleration = DefaultAcceleration;

        [SerializeField]
        private float _groundFriction = DefaultGroundFriction;

        [SerializeField]
        private float _brakingDeceleration = DefaultBrakingDeceleration;

        [SerializeField]
        private float _airControl = DefaultAirControl;

        [SerializeField]
        private float _airFriction = DefaultAirFriction;

        public float MaxSpeed
        {
            get => _maxSpeed;
            set => _maxSpeed = SanitizeNonNegative(value, DefaultMaxSpeed);
        }

        public float Acceleration
        {
            get => _acceleration;
            set => _acceleration = SanitizeNonNegative(value, DefaultAcceleration);
        }

        public float GroundFriction
        {
            get => _groundFriction;
            set => _groundFriction = SanitizeNonNegative(value, DefaultGroundFriction);
        }

        public float BrakingDeceleration
        {
            get => _brakingDeceleration;
            set => _brakingDeceleration = SanitizeNonNegative(value, DefaultBrakingDeceleration);
        }

        public float AirControl
        {
            get => _airControl;
            set => _airControl = SanitizeUnit(value, DefaultAirControl);
        }

        public float AirFriction
        {
            get => _airFriction;
            set => _airFriction = SanitizeNonNegative(value, DefaultAirFriction);
        }

        internal void Validate()
        {
            MaxSpeed = _maxSpeed;
            Acceleration = _acceleration;
            GroundFriction = _groundFriction;
            BrakingDeceleration = _brakingDeceleration;
            AirControl = _airControl;
            AirFriction = _airFriction;
        }

        private static float SanitizeNonNegative(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return fallback;
            }

            return Mathf.Max(0f, value);
        }

        private static float SanitizeUnit(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return fallback;
            }

            return Mathf.Clamp01(value);
        }
    }

    [Serializable]
    public sealed class JumpSettings
    {
        private const float DefaultImpulse = 6.5f;
        private const int DefaultMaxJumps = 2;
        private const float DefaultReleaseVelocityScale = 0.5f;
        private const float DefaultCoyoteTime = 0f;
        private const float DefaultBufferTime = 0f;

        [SerializeField]
        private float _impulse = DefaultImpulse;

        [SerializeField]
        private int _maxJumps = DefaultMaxJumps;

        [SerializeField]
        private float _releaseVelocityScale = DefaultReleaseVelocityScale;

        [SerializeField]
        private float _coyoteTime = DefaultCoyoteTime;

        [SerializeField]
        private float _bufferTime = DefaultBufferTime;

        public float Impulse
        {
            get => _impulse;
            set => _impulse = SanitizeNonNegative(value, DefaultImpulse);
        }

        public int MaxJumps
        {
            get => _maxJumps;
            set => _maxJumps = Mathf.Max(0, value);
        }

        public float ReleaseVelocityScale
        {
            get => _releaseVelocityScale;
            set => _releaseVelocityScale = SanitizeUnit(value, DefaultReleaseVelocityScale);
        }

        public float CoyoteTime
        {
            get => _coyoteTime;
            set => _coyoteTime = SanitizeNonNegative(value, DefaultCoyoteTime);
        }

        public float BufferTime
        {
            get => _bufferTime;
            set => _bufferTime = SanitizeNonNegative(value, DefaultBufferTime);
        }

        internal void Validate()
        {
            Impulse = _impulse;
            MaxJumps = _maxJumps;
            ReleaseVelocityScale = _releaseVelocityScale;
            CoyoteTime = _coyoteTime;
            BufferTime = _bufferTime;
        }

        private static float SanitizeNonNegative(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return fallback;
            }

            return Mathf.Max(0f, value);
        }

        private static float SanitizeUnit(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return fallback;
            }

            return Mathf.Clamp01(value);
        }
    }

    [Serializable]
    public sealed class CrouchSettings
    {
        private const float MinHeight = 0.02f;
        private const float DefaultHeight = 1.25f;
        private const float DefaultMaxSpeed = 3f;

        [SerializeField]
        private bool _enabled = true;

        [SerializeField]
        private float _height = DefaultHeight;

        [SerializeField]
        private float _maxSpeed = DefaultMaxSpeed;

        public bool Enabled
        {
            get => _enabled;
            set => _enabled = value;
        }

        public float Height
        {
            get => _height;
            set => _height = SanitizeMin(value, MinHeight, DefaultHeight);
        }

        public float MaxSpeed
        {
            get => _maxSpeed;
            set => _maxSpeed = SanitizeMin(value, 0f, DefaultMaxSpeed);
        }

        internal void Validate(float minCapsuleHeight, float maxCapsuleHeight)
        {
            var clampedMin = Mathf.Max(MinHeight, minCapsuleHeight);
            var clampedMax = Mathf.Max(clampedMin, maxCapsuleHeight);
            var sanitized = SanitizeMin(_height, clampedMin, DefaultHeight);
            _height = Mathf.Clamp(sanitized, clampedMin, clampedMax);
            MaxSpeed = _maxSpeed;
        }

        private static float SanitizeMin(float value, float min, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return Mathf.Max(min, fallback);
            }

            return Mathf.Max(min, value);
        }
    }

    [Serializable]
    public sealed class MotorSettings
    {
        private const float MinRadius = 0.01f;
        private const float MinMass = 0.001f;
        private const float MinSlopeDegrees = 0f;
        private const float MaxSlopeDegrees = 90f;
        private const float DefaultRadius = 0.5f;
        private const float DefaultHeight = 2.0f;
        private const float DefaultGravity = -9.81f;
        private const float DefaultMaxFallSpeed = 40f;
        private const float DefaultRotationRateDegrees = 540f;
        private const float DefaultSlopeLimitDegrees = 50f;
        private const float DefaultStepOffset = 0.45f;
        private const float DefaultPerchOffset = 0.5f;
        private const float DefaultPerchAdditionalHeight = 0.4f;
        private const float DefaultMass = 1f;
        private const int DefaultCollisionLayerMask = 1;

        [SerializeField]
        private float _radius = DefaultRadius;

        [SerializeField]
        private float _height = DefaultHeight;

        [SerializeField]
        private float _gravity = DefaultGravity;

        [SerializeField]
        private float _maxFallSpeed = DefaultMaxFallSpeed;

        [SerializeField]
        private float _rotationRateDegrees = DefaultRotationRateDegrees;

        [SerializeField]
        private float _slopeLimitDegrees = DefaultSlopeLimitDegrees;

        [SerializeField]
        private float _stepOffset = DefaultStepOffset;

        [SerializeField]
        private float _perchOffset = DefaultPerchOffset;

        [SerializeField]
        private float _perchAdditionalHeight = DefaultPerchAdditionalHeight;

        [SerializeField]
        private float _mass = DefaultMass;

        [SerializeField]
        private LayerMask _collisionLayers = new LayerMask { value = DefaultCollisionLayerMask };

        [SerializeField]
        private LocomotionSettings _locomotion = new LocomotionSettings();

        [SerializeField]
        private JumpSettings _jump = new JumpSettings();

        [SerializeField]
        private CrouchSettings _crouch = new CrouchSettings();

        private float _slopeLimitCos;
        private float _cachedSlopeDegrees = float.NaN;

        public float Radius
        {
            get => _radius;
            set
            {
                _radius = SanitizeMin(value, MinRadius, DefaultRadius);
                var minHeight = _radius * 2f;
                if (_height < minHeight)
                {
                    _height = minHeight;
                }
            }
        }

        public float Height
        {
            get => _height;
            set
            {
                var minHeight = _radius * 2f;
                _height = SanitizeMin(value, minHeight, Mathf.Max(minHeight, DefaultHeight));
            }
        }

        public float Gravity
        {
            get => _gravity;
            set => _gravity = SanitizeMax(value, 0f, DefaultGravity);
        }

        public float MaxFallSpeed
        {
            get => _maxFallSpeed;
            set => _maxFallSpeed = SanitizeMin(value, 0f, DefaultMaxFallSpeed);
        }

        public float RotationRateDegrees
        {
            get => _rotationRateDegrees;
            set => _rotationRateDegrees = SanitizeMin(value, 0f, DefaultRotationRateDegrees);
        }

        public float SlopeLimitDegrees
        {
            get => _slopeLimitDegrees;
            set
            {
                _slopeLimitDegrees = SanitizeRange(value, MinSlopeDegrees, MaxSlopeDegrees, DefaultSlopeLimitDegrees);
                UpdateSlopeCache();
            }
        }

        public float StepOffset
        {
            get => _stepOffset;
            set => _stepOffset = SanitizeMin(value, 0f, DefaultStepOffset);
        }

        public float PerchOffset
        {
            get => _perchOffset;
            set => _perchOffset = SanitizeMin(value, 0f, DefaultPerchOffset);
        }

        public float PerchAdditionalHeight
        {
            get => _perchAdditionalHeight;
            set => _perchAdditionalHeight = SanitizeMin(value, 0f, DefaultPerchAdditionalHeight);
        }

        public float Mass
        {
            get => _mass;
            set => _mass = SanitizeMin(value, MinMass, DefaultMass);
        }

        public LayerMask CollisionLayers
        {
            get => _collisionLayers;
            set => _collisionLayers = value;
        }

        public LocomotionSettings Locomotion => _locomotion ??= new LocomotionSettings();

        public JumpSettings Jump => _jump ??= new JumpSettings();

        public CrouchSettings Crouch => _crouch ??= new CrouchSettings();

        internal float SlopeLimitCos
        {
            get
            {
                if (_cachedSlopeDegrees != _slopeLimitDegrees)
                {
                    UpdateSlopeCache();
                }

                return _slopeLimitCos;
            }
        }

        public void Validate()
        {
            Radius = _radius;
            Height = _height;
            Gravity = _gravity;
            MaxFallSpeed = _maxFallSpeed;
            RotationRateDegrees = _rotationRateDegrees;
            SlopeLimitDegrees = _slopeLimitDegrees;
            StepOffset = _stepOffset;
            PerchOffset = _perchOffset;
            PerchAdditionalHeight = _perchAdditionalHeight;
            Mass = _mass;
            Locomotion.Validate();
            Jump.Validate();
            Crouch.Validate(_radius * 2f, _height);
        }

        private void UpdateSlopeCache()
        {
            _cachedSlopeDegrees = _slopeLimitDegrees;
            _slopeLimitCos = MotorMath.SlopeLimitCos(_slopeLimitDegrees);
        }

        private static float SanitizeMin(float value, float min, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return Mathf.Max(min, fallback);
            }

            return Mathf.Max(min, value);
        }

        private static float SanitizeMax(float value, float max, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return Mathf.Min(max, fallback);
            }

            return Mathf.Min(max, value);
        }

        private static float SanitizeRange(float value, float min, float max, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return Mathf.Clamp(fallback, min, max);
            }

            return Mathf.Clamp(value, min, max);
        }
    }
}
