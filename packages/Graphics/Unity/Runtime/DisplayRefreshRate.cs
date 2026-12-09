using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace UnityKits.Graphics
{
    [StructLayout(LayoutKind.Sequential)]
    public readonly struct DisplayRefreshRate : IEquatable<DisplayRefreshRate>, IComparable<DisplayRefreshRate>
    {
        private const int HashMultiplier = 397;
        private const uint UnitDenominator = 1u;

        public static DisplayRefreshRate Unspecified => default;

        public DisplayRefreshRate(uint numerator, uint denominator)
        {
            if (numerator > 0 && denominator == 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(denominator),
                    denominator,
                    "Refresh rate denominator must be positive when numerator is positive."
                );
            }

            Numerator = numerator;
            Denominator = numerator == 0 ? 0u : denominator;
        }

        public uint Numerator { get; }

        public uint Denominator { get; }

        public bool IsSpecified => Numerator > 0 && Denominator > 0;

        public double Value => IsSpecified ? (double)Numerator / Denominator : 0d;

        public static DisplayRefreshRate FromHz(uint hz) =>
            hz == 0 ? Unspecified : new DisplayRefreshRate(hz, UnitDenominator);

        public bool Equals(DisplayRefreshRate other)
        {
            if (!IsSpecified && !other.IsSpecified)
            {
                return true;
            }

            if (IsSpecified != other.IsSpecified)
            {
                return false;
            }

            return (ulong)Numerator * other.Denominator == (ulong)other.Numerator * Denominator;
        }

        public override bool Equals(object? obj) => obj is DisplayRefreshRate other && Equals(other);

        public override int GetHashCode()
        {
            if (!IsSpecified)
            {
                return 0;
            }

            if (Denominator == UnitDenominator)
            {
                unchecked
                {
                    return ((int)Numerator * HashMultiplier) ^ (int)UnitDenominator;
                }
            }

            var gcd = ComputeGcd(Numerator, Denominator);
            unchecked
            {
                return ((int)(Numerator / gcd) * HashMultiplier) ^ (int)(Denominator / gcd);
            }
        }

        public int CompareTo(DisplayRefreshRate other)
        {
            if (!IsSpecified && !other.IsSpecified)
            {
                return 0;
            }

            if (!IsSpecified)
            {
                return -1;
            }

            if (!other.IsSpecified)
            {
                return 1;
            }

            return ((ulong)Numerator * other.Denominator).CompareTo((ulong)other.Numerator * Denominator);
        }

        public override string ToString()
        {
            if (!IsSpecified)
            {
                return "Unspecified";
            }

            return Value.ToString("0.##", CultureInfo.InvariantCulture) + "Hz";
        }

        public static bool operator ==(DisplayRefreshRate left, DisplayRefreshRate right) => left.Equals(right);

        public static bool operator !=(DisplayRefreshRate left, DisplayRefreshRate right) => !left.Equals(right);

        public static bool operator <(DisplayRefreshRate left, DisplayRefreshRate right) => left.CompareTo(right) < 0;

        public static bool operator <=(DisplayRefreshRate left, DisplayRefreshRate right) => left.CompareTo(right) <= 0;

        public static bool operator >(DisplayRefreshRate left, DisplayRefreshRate right) => left.CompareTo(right) > 0;

        public static bool operator >=(DisplayRefreshRate left, DisplayRefreshRate right) => left.CompareTo(right) >= 0;

        private static uint ComputeGcd(uint a, uint b)
        {
            while (b != 0)
            {
                var r = a % b;
                a = b;
                b = r;
            }

            return a == 0 ? UnitDenominator : a;
        }
    }
}
