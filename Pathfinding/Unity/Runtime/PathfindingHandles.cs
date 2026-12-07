using System;

namespace UnityKits.Pathfinding
{
    public readonly struct PathRequestHandle : IEquatable<PathRequestHandle>
    {
        public static PathRequestHandle Invalid => default;

        internal readonly int _index;
        internal readonly uint _generation;

        internal PathRequestHandle(int index, uint generation)
        {
            _index = index;
            _generation = generation;
        }

        public bool IsValid => _generation != 0u;

        public bool Equals(PathRequestHandle other) => _index == other._index && _generation == other._generation;

        public override bool Equals(object? obj) => obj is PathRequestHandle other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_index, _generation);

        public static bool operator ==(PathRequestHandle left, PathRequestHandle right) => left.Equals(right);

        public static bool operator !=(PathRequestHandle left, PathRequestHandle right) => !left.Equals(right);
    }

    public readonly struct ObstacleHandle : IEquatable<ObstacleHandle>
    {
        public static ObstacleHandle Invalid => default;

        internal readonly int _index;
        internal readonly uint _generation;

        internal ObstacleHandle(int index, uint generation)
        {
            _index = index;
            _generation = generation;
        }

        public bool IsValid => _generation != 0u;

        public bool Equals(ObstacleHandle other) => _index == other._index && _generation == other._generation;

        public override bool Equals(object? obj) => obj is ObstacleHandle other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_index, _generation);

        public static bool operator ==(ObstacleHandle left, ObstacleHandle right) => left.Equals(right);

        public static bool operator !=(ObstacleHandle left, ObstacleHandle right) => !left.Equals(right);
    }

    public readonly struct AreaVolumeHandle : IEquatable<AreaVolumeHandle>
    {
        public static AreaVolumeHandle Invalid => default;

        internal readonly int _index;
        internal readonly uint _generation;

        internal AreaVolumeHandle(int index, uint generation)
        {
            _index = index;
            _generation = generation;
        }

        public bool IsValid => _generation != 0u;

        public bool Equals(AreaVolumeHandle other) => _index == other._index && _generation == other._generation;

        public override bool Equals(object? obj) => obj is AreaVolumeHandle other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_index, _generation);

        public static bool operator ==(AreaVolumeHandle left, AreaVolumeHandle right) => left.Equals(right);

        public static bool operator !=(AreaVolumeHandle left, AreaVolumeHandle right) => !left.Equals(right);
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

        public bool IsValid => _generation != 0u;

        public bool Equals(AvoidanceAgentHandle other) => _index == other._index && _generation == other._generation;

        public override bool Equals(object? obj) => obj is AvoidanceAgentHandle other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_index, _generation);

        public static bool operator ==(AvoidanceAgentHandle left, AvoidanceAgentHandle right) => left.Equals(right);

        public static bool operator !=(AvoidanceAgentHandle left, AvoidanceAgentHandle right) => !left.Equals(right);
    }
}
