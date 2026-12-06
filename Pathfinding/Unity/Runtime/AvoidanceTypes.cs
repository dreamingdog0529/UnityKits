using System;
using Unity.Mathematics;
using UnityEngine;

namespace UnityKits.Pathfinding
{
    public enum AvoidanceQuality : byte
    {
        FullOrca = 0,
        TimeSliced = 1,
        SeparationOnly = 2,
        Disabled = 3,
    }

    public readonly struct AvoidanceAgentHandle : IEquatable<AvoidanceAgentHandle>
    {
        public static AvoidanceAgentHandle Invalid => default;

        internal readonly int _index;
        internal readonly uint _generation;

        internal AvoidanceAgentHandle(int index, uint generation)
        {
            _index = index;
            _generation = generation;
        }

        public bool IsValid => _generation != 0;

        public bool Equals(AvoidanceAgentHandle other) => _index == other._index && _generation == other._generation;

        public override bool Equals(object obj) => obj is AvoidanceAgentHandle other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_index, _generation);

        public static bool operator ==(AvoidanceAgentHandle left, AvoidanceAgentHandle right) => left.Equals(right);

        public static bool operator !=(AvoidanceAgentHandle left, AvoidanceAgentHandle right) => !left.Equals(right);
    }

    public readonly struct AvoidanceAgentDescriptor : IEquatable<AvoidanceAgentDescriptor>
    {
        public const byte DefaultPriority = 50;
        public const uint AllLayersMask = uint.MaxValue;

        public readonly float3 Position;
        public readonly float3 CurrentVelocity;
        public readonly float3 PreferredVelocity;
        public readonly float Radius;
        public readonly float Height;
        public readonly float MaxSpeed;
        public readonly float TimeHorizon;
        public readonly float NeighborDistance;
        public readonly int MaxNeighbors;
        public readonly byte Priority;
        public readonly uint LayerMask;
        public readonly uint AreaMask;
        public readonly LocomotionMode Mode;
        public readonly float3 SurfaceNormal;
        public readonly AvoidanceQuality Quality;

        public AvoidanceAgentDescriptor(float3 position, float3 currentVelocity, float3 preferredVelocity, float radius = 0.4f, float height = 1.8f, float maxSpeed = 5.0f, float timeHorizon = 1.5f, float neighborDistance = 4.0f, int maxNeighbors = 12, byte priority = DefaultPriority, uint layerMask = AllLayersMask, uint areaMask = AgentProfile.AllAreasMask, LocomotionMode mode = LocomotionMode.Ground, float3 surfaceNormal = default, AvoidanceQuality quality = AvoidanceQuality.FullOrca)
        {
            Position = position;
            CurrentVelocity = currentVelocity;
            PreferredVelocity = preferredVelocity;
            Radius = math.isfinite(radius) ? math.max(0.05f, radius) : 0.4f;
            Height = math.isfinite(height) ? math.max(0.1f, height) : 1.8f;
            MaxSpeed = math.isfinite(maxSpeed) ? math.max(0f, maxSpeed) : 5.0f;
            TimeHorizon = math.isfinite(timeHorizon) ? math.max(0.1f, timeHorizon) : 1.5f;
            NeighborDistance = math.isfinite(neighborDistance) ? math.max(Radius * 2f, neighborDistance) : 4.0f;
            MaxNeighbors = math.clamp(maxNeighbors, 1, 24);
            Priority = (byte)math.clamp((int)priority, 0, 99);
            LayerMask = layerMask;
            AreaMask = areaMask;
            Mode = mode;
            SurfaceNormal = math.lengthsq(surfaceNormal) > 1e-4f ? math.normalize(surfaceNormal) : new float3(0f, 1f, 0f);
            Quality = quality;
        }

        public bool Equals(AvoidanceAgentDescriptor other) => Position.Equals(other.Position) && CurrentVelocity.Equals(other.CurrentVelocity) && PreferredVelocity.Equals(other.PreferredVelocity) && Radius.Equals(other.Radius) && Height.Equals(other.Height) && MaxSpeed.Equals(other.MaxSpeed) && TimeHorizon.Equals(other.TimeHorizon) && NeighborDistance.Equals(other.NeighborDistance) && MaxNeighbors == other.MaxNeighbors && Priority == other.Priority && LayerMask == other.LayerMask && AreaMask == other.AreaMask && Mode == other.Mode && SurfaceNormal.Equals(other.SurfaceNormal) && Quality == other.Quality;

        public override bool Equals(object obj) => obj is AvoidanceAgentDescriptor other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Position);
            hash.Add(CurrentVelocity);
            hash.Add(PreferredVelocity);
            hash.Add(Radius);
            hash.Add(Height);
            hash.Add(MaxSpeed);
            hash.Add(TimeHorizon);
            hash.Add(NeighborDistance);
            hash.Add(MaxNeighbors);
            hash.Add(Priority);
            hash.Add(LayerMask);
            hash.Add(AreaMask);
            hash.Add(Mode);
            hash.Add(SurfaceNormal);
            hash.Add(Quality);
            return hash.ToHashCode();
        }

        public static bool operator ==(AvoidanceAgentDescriptor left, AvoidanceAgentDescriptor right) => left.Equals(right);

        public static bool operator !=(AvoidanceAgentDescriptor left, AvoidanceAgentDescriptor right) => !left.Equals(right);
    }

    [Serializable]
    public sealed class AvoidanceSettings
    {
        [SerializeField]
        private float _cellSize = 2.0f;

        [SerializeField]
        private float _staticObstacleTimeHorizon = 0.6f;

        [SerializeField]
        private float _priorityWeightScale = 0.02f;

        [SerializeField]
        private float _lodTimeSliceDistance = 35f;

        [SerializeField]
        private float _lodSeparationDistance = 70f;

        [SerializeField]
        private int _timeSliceIntervalFrames = 3;

        [SerializeField]
        private int _initialCapacity = 256;

        public float CellSize
        {
            get => _cellSize;
            set => _cellSize = Mathf.Clamp(value, 0.25f, 32f);
        }

        public float StaticObstacleTimeHorizon
        {
            get => _staticObstacleTimeHorizon;
            set => _staticObstacleTimeHorizon = Mathf.Clamp(value, 0.05f, 5f);
        }

        public float PriorityWeightScale
        {
            get => _priorityWeightScale;
            set => _priorityWeightScale = Mathf.Clamp(value, 0f, 0.2f);
        }

        public float LodTimeSliceDistance
        {
            get => _lodTimeSliceDistance;
            set => _lodTimeSliceDistance = Mathf.Max(0f, value);
        }

        public float LodSeparationDistance
        {
            get => _lodSeparationDistance;
            set => _lodSeparationDistance = Mathf.Max(_lodTimeSliceDistance, value);
        }

        public int TimeSliceIntervalFrames
        {
            get => _timeSliceIntervalFrames;
            set => _timeSliceIntervalFrames = Mathf.Clamp(value, 1, 16);
        }

        public int InitialCapacity
        {
            get => _initialCapacity;
            set => _initialCapacity = Mathf.Clamp(value, 16, 65536);
        }

        public void Validate()
        {
            CellSize = _cellSize;
            StaticObstacleTimeHorizon = _staticObstacleTimeHorizon;
            PriorityWeightScale = _priorityWeightScale;
            LodTimeSliceDistance = _lodTimeSliceDistance;
            LodSeparationDistance = _lodSeparationDistance;
            TimeSliceIntervalFrames = _timeSliceIntervalFrames;
            InitialCapacity = _initialCapacity;
        }
    }
}
