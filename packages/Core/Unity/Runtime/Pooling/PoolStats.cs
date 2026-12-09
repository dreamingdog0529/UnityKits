#pragma warning disable CS1591
using System;

namespace UnityKits.Pooling
{
    public readonly struct PoolStats : IEquatable<PoolStats>
    {
        public PoolStats(
            int countActive,
            int countInactive,
            int maxCapacity,
            int maxActive,
            int peakActive,
            long totalRented,
            long totalCreated,
            long totalDestroyed
        )
        {
            CountActive = countActive;
            CountInactive = countInactive;
            MaxCapacity = maxCapacity;
            MaxActive = maxActive;
            PeakActive = peakActive;
            TotalRented = totalRented;
            TotalCreated = totalCreated;
            TotalDestroyed = totalDestroyed;
        }

        public int CountActive { get; }

        public int CountInactive { get; }

        public int CountAll => CountActive + CountInactive;

        public int MaxCapacity { get; }

        public int MaxActive { get; }

        public int PeakActive { get; }

        public long TotalRented { get; }

        public long TotalCreated { get; }

        public long TotalDestroyed { get; }

        public bool Equals(PoolStats other)
        {
            return CountActive == other.CountActive
                && CountInactive == other.CountInactive
                && MaxCapacity == other.MaxCapacity
                && MaxActive == other.MaxActive
                && PeakActive == other.PeakActive
                && TotalRented == other.TotalRented
                && TotalCreated == other.TotalCreated
                && TotalDestroyed == other.TotalDestroyed;
        }

        public override bool Equals(object? obj)
        {
            return obj is PoolStats other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = CountActive;
                hash = (hash * 397) ^ CountInactive;
                hash = (hash * 397) ^ MaxCapacity;
                hash = (hash * 397) ^ MaxActive;
                hash = (hash * 397) ^ PeakActive;
                hash = (hash * 397) ^ TotalRented.GetHashCode();
                hash = (hash * 397) ^ TotalCreated.GetHashCode();
                hash = (hash * 397) ^ TotalDestroyed.GetHashCode();
                return hash;
            }
        }

        public static bool operator ==(PoolStats left, PoolStats right) => left.Equals(right);

        public static bool operator !=(PoolStats left, PoolStats right) => !left.Equals(right);

        public override string ToString()
        {
            return $"Active={CountActive}, Inactive={CountInactive}, MaxCapacity={MaxCapacity}, PeakActive={PeakActive}";
        }
    }
}
