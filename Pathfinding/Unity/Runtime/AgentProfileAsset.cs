using Unity.Collections;
using UnityEngine;

namespace UnityKits.Pathfinding
{
    [CreateAssetMenu(fileName = "AgentProfile", menuName = "UnityKits/Pathfinding/Agent Profile")]
    public sealed class AgentProfileAsset : ScriptableObject
    {
        [SerializeField]
        private LocomotionMode _mode = LocomotionMode.Ground;

        [SerializeField]
        private PathSmoothingMode _smoothing = PathSmoothingMode.StringPull;

        [SerializeField]
        private float _radius = 0.4f;

        [SerializeField]
        private float _height = 1.8f;

        [SerializeField]
        private uint _areaMask = AgentProfile.AllAreasMask;

        [SerializeField]
        private float _maxSlopeAngleDegrees = 45f;

        [SerializeField]
        private float _maxStepHeight = 0.45f;

        [SerializeField]
        private float _maxDropHeight = 2.0f;

        [SerializeField]
        private float _maxSurfaceAngleDeltaDegrees = 95f;

        [SerializeField]
        private float _wallCostMultiplier = 1.0f;

        [SerializeField]
        private float _preferredWallClearance = 1.0f;

        [SerializeField]
        private float _verticalCostMultiplier = 1.15f;

        [SerializeField]
        private float _turnRadius = 0.5f;

        public AgentProfile ToProfile() => new(_mode, _smoothing, _radius, _height, _areaMask, default(FixedList32Bytes<byte>), _maxSlopeAngleDegrees, _maxStepHeight, _maxDropHeight, _maxSurfaceAngleDeltaDegrees, _wallCostMultiplier, _preferredWallClearance, _verticalCostMultiplier, _turnRadius);

        private void OnValidate()
        {
            var sanitized = ToProfile();
            _radius = sanitized.Radius;
            _height = sanitized.Height;
            _maxSlopeAngleDegrees = sanitized.MaxSlopeAngleDegrees;
            _maxStepHeight = sanitized.MaxStepHeight;
            _maxDropHeight = sanitized.MaxDropHeight;
            _maxSurfaceAngleDeltaDegrees = sanitized.MaxSurfaceAngleDeltaDegrees;
            _wallCostMultiplier = sanitized.WallCostMultiplier;
            _preferredWallClearance = sanitized.PreferredWallClearance;
            _verticalCostMultiplier = sanitized.VerticalCostMultiplier;
            _turnRadius = sanitized.TurnRadius;
        }
    }
}
