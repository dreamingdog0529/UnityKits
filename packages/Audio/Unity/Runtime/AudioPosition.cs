using System;

namespace UnityKits.Audio
{
    public readonly struct AudioPosition : IEquatable<AudioPosition>
    {
        public static AudioPosition Zero => default;

        public AudioPosition(float x, float y, float z)
        {
            X = ValidateCoordinate(x, nameof(x));
            Y = ValidateCoordinate(y, nameof(y));
            Z = ValidateCoordinate(z, nameof(z));
        }

        public float X { get; }

        public float Y { get; }

        public float Z { get; }

        public float DistanceSquaredTo(AudioPosition other)
        {
            var dx = X - other.X;
            var dy = Y - other.Y;
            var dz = Z - other.Z;
            return (dx * dx) + (dy * dy) + (dz * dz);
        }

        public bool Equals(AudioPosition other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);

        public override bool Equals(object? obj) => obj is AudioPosition other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y, Z);

        public override string ToString() => $"({X}, {Y}, {Z})";

        public static bool operator ==(AudioPosition left, AudioPosition right) => left.Equals(right);

        public static bool operator !=(AudioPosition left, AudioPosition right) => !left.Equals(right);

        private static float ValidateCoordinate(float value, string paramName)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(paramName, value, "Position coordinate must be a finite number.");
            }

            return value == 0f ? 0f : value;
        }
    }
}
