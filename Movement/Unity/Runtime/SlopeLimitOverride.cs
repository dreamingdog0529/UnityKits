using UnityEngine;
using UnityKits.Movement.Inspector;

namespace UnityKits.Movement
{
    public sealed class SlopeLimitOverride : MonoBehaviour
    {
        private const float MinSlopeDegrees = 0f;
        private const float MaxSlopeDegrees = 90f;
        private const float DefaultSlopeDegrees = 50f;

        [InspectorGroup("坂制限")]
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

        [InspectorGroup("操作", Foldable = false)]
        [InspectorButton("既定値に戻す", Mode = InspectorButtonMode.EditModeOnly)]
        private void ResetSlopeLimit()
        {
            _slopeLimitDegrees = DefaultSlopeDegrees;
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
