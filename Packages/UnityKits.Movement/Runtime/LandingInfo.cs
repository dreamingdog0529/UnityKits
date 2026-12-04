using System;

namespace UnityKits.Movement
{
    public readonly struct LandingInfo : IEquatable<LandingInfo>
    {
        public LandingInfo(float fallSpeed, GroundInfo ground)
        {
            FallSpeed = fallSpeed;
            Ground = ground;
        }

        public float FallSpeed { get; }

        public GroundInfo Ground { get; }

        public bool Equals(LandingInfo other)
        {
            return FallSpeed.Equals(other.FallSpeed) && Ground.Equals(other.Ground);
        }

        public override bool Equals(object obj)
        {
            return obj is LandingInfo other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(FallSpeed, Ground);
        }

        public static bool operator ==(LandingInfo left, LandingInfo right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(LandingInfo left, LandingInfo right)
        {
            return !left.Equals(right);
        }
    }
}
