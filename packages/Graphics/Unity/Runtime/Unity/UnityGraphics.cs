using System;
using UnityEngine;

namespace UnityKits.Graphics
{
    public static class UnityGraphics
    {
        public static GraphicsService CreateService(
            DisplayFullScreenMode preferredFullScreenMode = DisplayFullScreenMode.FullScreenWindow
        ) => new GraphicsService(new UnityGraphicsApplier(), new UnityGraphicsDisplaySource(), preferredFullScreenMode);

        public static GraphicsServiceBuilder CreateBuilder() =>
            GraphicsService.Create(new UnityGraphicsApplier(), new UnityGraphicsDisplaySource());

        public static FullScreenMode ToUnity(this DisplayFullScreenMode mode) =>
            mode switch
            {
                DisplayFullScreenMode.ExclusiveFullScreen => FullScreenMode.ExclusiveFullScreen,
                DisplayFullScreenMode.FullScreenWindow => FullScreenMode.FullScreenWindow,
                DisplayFullScreenMode.MaximizedWindow => FullScreenMode.MaximizedWindow,
                DisplayFullScreenMode.Windowed => FullScreenMode.Windowed,
                _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Invalid full-screen mode."),
            };

        public static DisplayFullScreenMode ToDisplayFullScreenMode(this FullScreenMode mode) =>
            mode switch
            {
                FullScreenMode.ExclusiveFullScreen => DisplayFullScreenMode.ExclusiveFullScreen,
                FullScreenMode.FullScreenWindow => DisplayFullScreenMode.FullScreenWindow,
                FullScreenMode.MaximizedWindow => DisplayFullScreenMode.MaximizedWindow,
                FullScreenMode.Windowed => DisplayFullScreenMode.Windowed,
                _ => DisplayFullScreenMode.FullScreenWindow,
            };

        public static RefreshRate ToUnity(this DisplayRefreshRate refreshRate) =>
            new RefreshRate { numerator = refreshRate.Numerator, denominator = refreshRate.Denominator };

        public static DisplayRefreshRate ToDisplayRefreshRate(this RefreshRate refreshRate) =>
            refreshRate.numerator > 0 && refreshRate.denominator > 0
                ? new DisplayRefreshRate(refreshRate.numerator, refreshRate.denominator)
                : DisplayRefreshRate.Unspecified;

        public static Resolution ToUnity(this DisplayResolution resolution)
        {
            if (resolution.Width <= 0 || resolution.Height <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(resolution),
                    resolution,
                    "Resolution width and height must be positive."
                );
            }

            return new Resolution
            {
                width = resolution.Width,
                height = resolution.Height,
                refreshRateRatio = resolution.RefreshRate.ToUnity(),
            };
        }

        public static DisplayResolution ToDisplayResolution(this Resolution resolution) =>
            new DisplayResolution(
                resolution.width,
                resolution.height,
                resolution.refreshRateRatio.ToDisplayRefreshRate()
            );
    }
}
