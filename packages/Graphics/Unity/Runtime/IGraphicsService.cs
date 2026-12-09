using System;
using System.Collections.Generic;

namespace UnityKits.Graphics
{
    public interface IGraphicsService
    {
        IReadOnlyList<DisplayResolution> AvailableResolutions { get; }

        IReadOnlyList<string> QualityLevelNames { get; }

        DisplayResolution Resolution { get; }

        int ResolutionWidth { get; }

        int ResolutionHeight { get; }

        DisplayFullScreenMode FullScreenMode { get; }

        bool IsFullScreen { get; }

        int QualityLevel { get; }

        string? QualityLevelName { get; }

        int VSyncCount { get; }

        bool VSyncEnabled { get; }

        int TargetFrameRate { get; }

        DisplayFullScreenMode PreferredFullScreenMode { get; }

        event Action<DisplayResolution>? ResolutionChanged;

        event Action<DisplayFullScreenMode>? FullScreenModeChanged;

        event Action<bool>? IsFullScreenChanged;

        event Action<int>? QualityLevelChanged;

        event Action<int>? VSyncCountChanged;

        event Action<bool>? VSyncEnabledChanged;

        event Action<int>? TargetFrameRateChanged;

        event Action<GraphicsSettingsSnapshot>? SettingsChanged;

        void SetResolution(int width, int height);

        void SetResolution(DisplayResolution resolution);

        void SetResolution(int width, int height, DisplayFullScreenMode fullScreenMode);

        void SetResolution(DisplayResolution resolution, DisplayFullScreenMode fullScreenMode);

        void SetFullScreenMode(DisplayFullScreenMode fullScreenMode);

        void SetFullScreen(bool isFullScreen);

        void SetQualityLevel(int qualityLevel, bool applyExpensiveChanges = true);

        void SetQualityLevel(string qualityLevelName, bool applyExpensiveChanges = true);

        bool TrySetQualityLevel(string? qualityLevelName, bool applyExpensiveChanges = true);

        void SetVSyncCount(int vSyncCount);

        void SetVSyncEnabled(bool enabled);

        void SetTargetFrameRate(int targetFrameRate);

        GraphicsSettingsSnapshot CaptureSnapshot();

        void ApplySnapshot(GraphicsSettingsSnapshot snapshot, bool applyExpensiveChanges = true);

        void Refresh();

        IDisposable BeginBatch();
    }
}
