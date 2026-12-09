using System;
using R3;

namespace UnityKits.Graphics
{
    public static class GraphicsR3Extensions
    {
        public static Observable<DisplayResolution> ObserveResolution(
            this IGraphicsService graphics,
            bool replayCurrent = true
        )
        {
            if (graphics is null)
            {
                throw new ArgumentNullException(nameof(graphics));
            }

            return new GraphicsPropertyObservable<DisplayResolution>(
                graphics,
                static g => g.Resolution,
                static (g, h) => g.ResolutionChanged += h,
                static (g, h) => g.ResolutionChanged -= h,
                replayCurrent
            );
        }

        public static Observable<int> ObserveResolutionWidth(this IGraphicsService graphics, bool replayCurrent = true)
        {
            if (graphics is null)
            {
                throw new ArgumentNullException(nameof(graphics));
            }

            return new ResolutionDimensionObservable(graphics, static r => r.Width, replayCurrent);
        }

        public static Observable<int> ObserveResolutionHeight(this IGraphicsService graphics, bool replayCurrent = true)
        {
            if (graphics is null)
            {
                throw new ArgumentNullException(nameof(graphics));
            }

            return new ResolutionDimensionObservable(graphics, static r => r.Height, replayCurrent);
        }

        public static Observable<DisplayFullScreenMode> ObserveFullScreenMode(
            this IGraphicsService graphics,
            bool replayCurrent = true
        )
        {
            if (graphics is null)
            {
                throw new ArgumentNullException(nameof(graphics));
            }

            return new GraphicsPropertyObservable<DisplayFullScreenMode>(
                graphics,
                static g => g.FullScreenMode,
                static (g, h) => g.FullScreenModeChanged += h,
                static (g, h) => g.FullScreenModeChanged -= h,
                replayCurrent
            );
        }

        public static Observable<bool> ObserveIsFullScreen(this IGraphicsService graphics, bool replayCurrent = true)
        {
            if (graphics is null)
            {
                throw new ArgumentNullException(nameof(graphics));
            }

            return new GraphicsPropertyObservable<bool>(
                graphics,
                static g => g.IsFullScreen,
                static (g, h) => g.IsFullScreenChanged += h,
                static (g, h) => g.IsFullScreenChanged -= h,
                replayCurrent
            );
        }

        public static Observable<int> ObserveQualityLevel(this IGraphicsService graphics, bool replayCurrent = true)
        {
            if (graphics is null)
            {
                throw new ArgumentNullException(nameof(graphics));
            }

            return new GraphicsPropertyObservable<int>(
                graphics,
                static g => g.QualityLevel,
                static (g, h) => g.QualityLevelChanged += h,
                static (g, h) => g.QualityLevelChanged -= h,
                replayCurrent
            );
        }

        public static Observable<string?> ObserveQualityLevelName(
            this IGraphicsService graphics,
            bool replayCurrent = true
        )
        {
            if (graphics is null)
            {
                throw new ArgumentNullException(nameof(graphics));
            }

            return new QualityLevelNameObservable(graphics, replayCurrent);
        }

        public static Observable<int> ObserveVSyncCount(this IGraphicsService graphics, bool replayCurrent = true)
        {
            if (graphics is null)
            {
                throw new ArgumentNullException(nameof(graphics));
            }

            return new GraphicsPropertyObservable<int>(
                graphics,
                static g => g.VSyncCount,
                static (g, h) => g.VSyncCountChanged += h,
                static (g, h) => g.VSyncCountChanged -= h,
                replayCurrent
            );
        }

        public static Observable<bool> ObserveVSyncEnabled(this IGraphicsService graphics, bool replayCurrent = true)
        {
            if (graphics is null)
            {
                throw new ArgumentNullException(nameof(graphics));
            }

            return new GraphicsPropertyObservable<bool>(
                graphics,
                static g => g.VSyncEnabled,
                static (g, h) => g.VSyncEnabledChanged += h,
                static (g, h) => g.VSyncEnabledChanged -= h,
                replayCurrent
            );
        }

        public static Observable<int> ObserveTargetFrameRate(this IGraphicsService graphics, bool replayCurrent = true)
        {
            if (graphics is null)
            {
                throw new ArgumentNullException(nameof(graphics));
            }

            return new GraphicsPropertyObservable<int>(
                graphics,
                static g => g.TargetFrameRate,
                static (g, h) => g.TargetFrameRateChanged += h,
                static (g, h) => g.TargetFrameRateChanged -= h,
                replayCurrent
            );
        }

        public static Observable<GraphicsSettingsSnapshot> ObserveSettings(
            this IGraphicsService graphics,
            bool replayCurrent = true
        )
        {
            if (graphics is null)
            {
                throw new ArgumentNullException(nameof(graphics));
            }

            return new GraphicsPropertyObservable<GraphicsSettingsSnapshot>(
                graphics,
                static g => g.CaptureSnapshot(),
                static (g, h) => g.SettingsChanged += h,
                static (g, h) => g.SettingsChanged -= h,
                replayCurrent
            );
        }
    }
}
