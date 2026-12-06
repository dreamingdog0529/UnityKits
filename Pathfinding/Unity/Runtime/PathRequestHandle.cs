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

        public bool IsValid => _generation != 0;

        public bool Equals(PathRequestHandle other) => _index == other._index && _generation == other._generation;

        public override bool Equals(object obj) => obj is PathRequestHandle other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_index, _generation);

        public static bool operator ==(PathRequestHandle left, PathRequestHandle right) => left.Equals(right);

        public static bool operator !=(PathRequestHandle left, PathRequestHandle right) => !left.Equals(right);
    }
}
