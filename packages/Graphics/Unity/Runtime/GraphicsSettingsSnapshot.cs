using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace UnityKits.Graphics
{
    [StructLayout(LayoutKind.Sequential)]
    public readonly struct GraphicsSettingsSnapshot : IEquatable<GraphicsSettingsSnapshot>
    {
        private const int HashMultiplier = 397;
        private const int VSyncDisabledCount = 0;
        private const int VSyncEnabledCount = 1;

        public GraphicsSettingsSnapshot(
            DisplayResolution resolution,
            DisplayFullScreenMode fullScreenMode,
            int qualityLevel,
            int vSyncCount,
            int targetFrameRate
        )
        {
            Resolution = resolution;
            FullScreenMode = fullScreenMode;
            QualityLevel = qualityLevel;
            VSyncCount = vSyncCount;
            TargetFrameRate = targetFrameRate;
        }

        public DisplayResolution Resolution { get; }

        public DisplayFullScreenMode FullScreenMode { get; }

        public bool IsFullScreen => FullScreenMode != DisplayFullScreenMode.Windowed;

        public int QualityLevel { get; }

        public int VSyncCount { get; }

        public bool VSyncEnabled => VSyncCount > 0;

        public int TargetFrameRate { get; }

        public GraphicsSettingsSnapshot WithResolution(int width, int height) =>
            WithResolution(new DisplayResolution(width, height));

        public GraphicsSettingsSnapshot WithResolution(DisplayResolution resolution) =>
            new GraphicsSettingsSnapshot(resolution, FullScreenMode, QualityLevel, VSyncCount, TargetFrameRate);

        public GraphicsSettingsSnapshot WithFullScreenMode(DisplayFullScreenMode fullScreenMode)
        {
            GraphicsService.ValidateFullScreenMode(fullScreenMode, nameof(fullScreenMode));
            return new GraphicsSettingsSnapshot(Resolution, fullScreenMode, QualityLevel, VSyncCount, TargetFrameRate);
        }

        public GraphicsSettingsSnapshot WithFullScreen(
            bool isFullScreen,
            DisplayFullScreenMode preferredFullScreenMode = DisplayFullScreenMode.FullScreenWindow
        )
        {
            var mode = isFullScreen
                ? GraphicsService.ValidatePreferredFullScreenMode(
                    preferredFullScreenMode,
                    nameof(preferredFullScreenMode)
                )
                : DisplayFullScreenMode.Windowed;

            return new GraphicsSettingsSnapshot(Resolution, mode, QualityLevel, VSyncCount, TargetFrameRate);
        }

        public GraphicsSettingsSnapshot WithQualityLevel(int qualityLevel) =>
            new GraphicsSettingsSnapshot(Resolution, FullScreenMode, qualityLevel, VSyncCount, TargetFrameRate);

        public GraphicsSettingsSnapshot WithVSyncCount(int vSyncCount) =>
            new GraphicsSettingsSnapshot(Resolution, FullScreenMode, QualityLevel, vSyncCount, TargetFrameRate);

        public GraphicsSettingsSnapshot WithVSyncEnabled(bool enabled) =>
            new GraphicsSettingsSnapshot(
                Resolution,
                FullScreenMode,
                QualityLevel,
                enabled ? VSyncEnabledCount : VSyncDisabledCount,
                TargetFrameRate
            );

        public GraphicsSettingsSnapshot WithTargetFrameRate(int targetFrameRate) =>
            new GraphicsSettingsSnapshot(Resolution, FullScreenMode, QualityLevel, VSyncCount, targetFrameRate);

        public bool Equals(GraphicsSettingsSnapshot other) =>
            Resolution.Equals(other.Resolution)
            && FullScreenMode == other.FullScreenMode
            && QualityLevel == other.QualityLevel
            && VSyncCount == other.VSyncCount
            && TargetFrameRate == other.TargetFrameRate;

        public override bool Equals(object? obj) => obj is GraphicsSettingsSnapshot other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Resolution.GetHashCode();
                hash = (hash * HashMultiplier) ^ (int)FullScreenMode;
                hash = (hash * HashMultiplier) ^ QualityLevel;
                hash = (hash * HashMultiplier) ^ VSyncCount;
                hash = (hash * HashMultiplier) ^ TargetFrameRate;
                return hash;
            }
        }

        public override string ToString() =>
            string.Concat(
                Resolution.ToString(),
                ", ",
                FullScreenMode.ToString(),
                ", Quality=",
                QualityLevel.ToString(CultureInfo.InvariantCulture),
                ", VSync=",
                VSyncCount.ToString(CultureInfo.InvariantCulture),
                ", TargetFPS=",
                TargetFrameRate.ToString(CultureInfo.InvariantCulture)
            );

        public static bool operator ==(GraphicsSettingsSnapshot left, GraphicsSettingsSnapshot right) =>
            left.Equals(right);

        public static bool operator !=(GraphicsSettingsSnapshot left, GraphicsSettingsSnapshot right) =>
            !left.Equals(right);
    }
}
