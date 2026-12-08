using System;
using UnityEngine;

namespace UnityKits.Input.OnScreenControls
{
    [Serializable]
    public sealed class OnScreenStickSettings : ISerializationCallbackReceiver
    {
        public const float DefaultMovementRange = 50f;
        public const float MinMovementRange = 1f;
        public const float MaxMovementRange = 10000f;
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

        public void Validate()
        {
            MovementRange = _movementRange;
            DeadZone = _deadZone;
            Sensitivity = _sensitivity;
            ResponseExponent = _responseExponent;
        }

        public void OnBeforeSerialize() { }

        public void OnAfterDeserialize()
        {
            Validate();
        }

        internal static float SanitizeMovementRange(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return DefaultMovementRange;
            }

            return Mathf.Clamp(value, MinMovementRange, MaxMovementRange);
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
