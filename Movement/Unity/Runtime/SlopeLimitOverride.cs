using UnityEngine;

namespace UnityKits.Movement
{
    public sealed class SlopeLimitOverride : MonoBehaviour
    {
        private const float MinSlopeDegrees = 0f;
        private const float MaxSlopeDegrees = 90f;
        internal const float DefaultSlopeDegrees = 50f;

        [SerializeField]
        private float _slopeLimitDegrees = DefaultSlopeDegrees;

        public float SlopeLimitDegrees
        {
            get => _slopeLimitDegrees;
            set => _slopeLimitDegrees = ClampSlope(value);
        }

        private void OnValidate()
        {
            _slopeLimitDegrees = ClampSlope(_slopeLimitDegrees);
        }

        private static float ClampSlope(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return DefaultSlopeDegrees;
            }

            return Mathf.Clamp(value, MinSlopeDegrees, MaxSlopeDegrees);
        }
    }
}
