using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace UnityKits.Graphics
{
    [StructLayout(LayoutKind.Sequential)]
    public readonly struct DisplayResolution : IEquatable<DisplayResolution>, IComparable<DisplayResolution>
    {
        private const int HashMultiplier = 397;

        public DisplayResolution(int width, int height)
            : this(width, height, DisplayRefreshRate.Unspecified) { }

        public DisplayResolution(int width, int height, DisplayRefreshRate refreshRate)
        {
            if (width <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width), width, "Resolution width must be positive.");
            }

            if (height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(height), height, "Resolution height must be positive.");
            }

            Width = width;
            Height = height;
            RefreshRate = refreshRate;
        }

        public int Width { get; }

        public int Height { get; }

        public DisplayRefreshRate RefreshRate { get; }

        public long PixelCount => (long)Width * Height;

        public double AspectRatio => Height > 0 ? (double)Width / Height : 0d;

        public DisplayResolution WithRefreshRate(DisplayRefreshRate refreshRate) =>
            new DisplayResolution(Width, Height, refreshRate);

        public bool HasSameSize(DisplayResolution other) => Width == other.Width && Height == other.Height;

        public bool Equals(DisplayResolution other) =>
            Width == other.Width && Height == other.Height && RefreshRate.Equals(other.RefreshRate);

        public override bool Equals(object? obj) => obj is DisplayResolution other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Width;
                hash = (hash * HashMultiplier) ^ Height;
                hash = (hash * HashMultiplier) ^ RefreshRate.GetHashCode();
                return hash;
            }
        }

        public int CompareTo(DisplayResolution other)
        {
            var areaComparison = PixelCount.CompareTo(other.PixelCount);
            if (areaComparison != 0)
            {
                return areaComparison;
            }

            var widthComparison = Width.CompareTo(other.Width);
            if (widthComparison != 0)
            {
                return widthComparison;
            }

            var heightComparison = Height.CompareTo(other.Height);
            if (heightComparison != 0)
            {
                return heightComparison;
            }

            return RefreshRate.CompareTo(other.RefreshRate);
        }

        public override string ToString()
        {
            var size =
                Width.ToString(CultureInfo.InvariantCulture) + "x" + Height.ToString(CultureInfo.InvariantCulture);
            return RefreshRate.IsSpecified ? size + " @ " + RefreshRate.ToString() : size;
        }

        public static bool operator ==(DisplayResolution left, DisplayResolution right) => left.Equals(right);

        public static bool operator !=(DisplayResolution left, DisplayResolution right) => !left.Equals(right);

        public static bool operator <(DisplayResolution left, DisplayResolution right) => left.CompareTo(right) < 0;

        public static bool operator <=(DisplayResolution left, DisplayResolution right) => left.CompareTo(right) <= 0;

        public static bool operator >(DisplayResolution left, DisplayResolution right) => left.CompareTo(right) > 0;

        public static bool operator >=(DisplayResolution left, DisplayResolution right) => left.CompareTo(right) >= 0;
    }
}
