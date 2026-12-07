using System;
using UnityEngine;

namespace UnityKits.Input.OnScreenControls
{
    [Serializable]
    public sealed class OnScreenStickSettings
    {
        public const float DefaultMovementRange = 50f;
        public const float MinMovementRange = 1f;
        public const float DefaultDeadZone = 0.1f;
        public const float MinDeadZone = 0f;
        public const float MaxDeadZone = 0.99f;
        public const float DefaultSensitivity = 1f;
        public const float MinSensitivity = 0.01f;
        public const float MaxSensitivity = 10f;
        public const float DefaultResponseExponent = 1f;
        public const float MinResponseExponent = 0.1f;
        public const float MaxResponseExponent = 5f;

        [SerializeField]
        private OnScreenStickMode _mode = OnScreenStickMode.Floating;

        [SerializeField]
        private OnScreenStickAxis _axis = OnScreenStickAxis.Both;

        [SerializeField]
        private float _movementRange = DefaultMovementRange;

        [SerializeField]
        private float _deadZone = DefaultDeadZone;

        [SerializeField]
        private bool _remapDeadZone = true;

        [SerializeField]
        private float _sensitivity = DefaultSensitivity;

        [SerializeField]
        private float _responseExponent = DefaultResponseExponent;

        [SerializeField]
        private bool _clampOriginToBounds = true;

        public OnScreenStickMode Mode
        {
            get => _mode;
            set => _mode = value;
        }

        public OnScreenStickAxis Axis
        {
            get => _axis;
            set => _axis = value;
        }

        public float MovementRange
        {
            get => _movementRange;
            set => _movementRange = SanitizeMovementRange(value);
        }

        public float DeadZone
        {
            get => _deadZone;
            set => _deadZone = SanitizeDeadZone(value);
        }

        public bool RemapDeadZone
        {
            get => _remapDeadZone;
            set => _remapDeadZone = value;
        }

        public float Sensitivity
        {
            get => _sensitivity;
            set => _sensitivity = SanitizeSensitivity(value);
        }

        public float ResponseExponent
        {
            get => _responseExponent;
            set => _responseExponent = SanitizeResponseExponent(value);
        }

        public bool ClampOriginToBounds
        {
            get => _clampOriginToBounds;
            set => _clampOriginToBounds = value;
        }

        public OnScreenStickSettings SetMode(OnScreenStickMode mode)
        {
            Mode = mode;
            return this;
        }

        public OnScreenStickSettings SetAxis(OnScreenStickAxis axis)
        {
            Axis = axis;
            return this;
        }

        public OnScreenStickSettings SetMovementRange(float movementRange)
        {
            MovementRange = movementRange;
            return this;
        }

        public OnScreenStickSettings SetDeadZone(float deadZone)
        {
            DeadZone = deadZone;
            return this;
        }

        public OnScreenStickSettings SetRemapDeadZone(bool remapDeadZone)
        {
            RemapDeadZone = remapDeadZone;
            return this;
        }

        public OnScreenStickSettings SetSensitivity(float sensitivity)
        {
            Sensitivity = sensitivity;
            return this;
        }

        public OnScreenStickSettings SetResponseExponent(float responseExponent)
        {
            ResponseExponent = responseExponent;
            return this;
        }

        public OnScreenStickSettings SetClampOriginToBounds(bool clampOriginToBounds)
        {
            ClampOriginToBounds = clampOriginToBounds;
            return this;
        }

        public OnScreenStickSettings Validate()
        {
            MovementRange = _movementRange;
            DeadZone = _deadZone;
            Sensitivity = _sensitivity;
            ResponseExponent = _responseExponent;
            return this;
        }

        internal static float SanitizeMovementRange(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return DefaultMovementRange;
            }

            return Mathf.Max(value, MinMovementRange);
        }

        internal static float SanitizeDeadZone(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return 0f;
            }

            return Mathf.Clamp(value, MinDeadZone, MaxDeadZone);
        }

        internal static float SanitizeSensitivity(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return DefaultSensitivity;
            }

            return Mathf.Clamp(value, MinSensitivity, MaxSensitivity);
        }

        internal static float SanitizeResponseExponent(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return DefaultResponseExponent;
            }

            return Mathf.Clamp(value, MinResponseExponent, MaxResponseExponent);
        }
    }
}
