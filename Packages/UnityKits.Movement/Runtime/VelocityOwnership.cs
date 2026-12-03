using System;

namespace UnityKits.Movement
{
    public readonly struct VelocityOwnership : IEquatable<VelocityOwnership>
    {
        private const int FallbackPriority = -1000;

        private VelocityOwnership(bool claimsOwnership, int priority)
        {
            ClaimsOwnership = claimsOwnership;
            Priority = priority;
        }

        public static VelocityOwnership None => new VelocityOwnership(false, 0);

        public static VelocityOwnership Fallback => new VelocityOwnership(true, FallbackPriority);

        public static VelocityOwnership Claim(int priority)
        {
            return new VelocityOwnership(true, priority);
        }

        public bool ClaimsOwnership { get; }

        public int Priority { get; }

        public bool Outranks(VelocityOwnership other)
        {
            if (ClaimsOwnership != other.ClaimsOwnership)
            {
                return ClaimsOwnership;
            }

            return Priority > other.Priority;
        }

        public bool Equals(VelocityOwnership other)
        {
            return ClaimsOwnership == other.ClaimsOwnership && Priority == other.Priority;
        }

        public override bool Equals(object obj)
        {
            return obj is VelocityOwnership other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(ClaimsOwnership, Priority);
        }

        public static bool operator ==(VelocityOwnership left, VelocityOwnership right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(VelocityOwnership left, VelocityOwnership right)
        {
            return !left.Equals(right);
        }
    }
}
