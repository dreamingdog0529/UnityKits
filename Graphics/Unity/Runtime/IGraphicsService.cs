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

        event Action<DisplayResolution>? ResolutionChanged;

        event Action<DisplayFullScreenMode>? FullScreenModeChanged;

        event Action<bool>? IsFullScreenChanged;

        event Action<int>? QualityLevelChanged;

        event Action<int>? VSyncCountChanged;

        event Action<bool>? VSyncEnabledChanged;

        event Action<int>? TargetFrameRateChanged;

        event Action<GraphicsSettingsSnapshot>? SettingsChanged;

        IGraphicsService SetResolution(int width, int height);

        IGraphicsService SetResolution(DisplayResolution resolution);

        IGraphicsService SetResolution(int width, int height, DisplayFullScreenMode fullScreenMode);

        IGraphicsService SetFullScreenMode(DisplayFullScreenMode fullScreenMode);

        IGraphicsService SetFullScreen(bool isFullScreen);

        IGraphicsService SetQualityLevel(int qualityLevel, bool applyExpensiveChanges = true);

        IGraphicsService SetQualityLevel(string qualityLevelName, bool applyExpensiveChanges = true);

        bool TrySetQualityLevel(string qualityLevelName, bool applyExpensiveChanges = true);

        IGraphicsService SetVSyncCount(int vSyncCount);

        IGraphicsService SetVSyncEnabled(bool enabled);

        IGraphicsService SetTargetFrameRate(int targetFrameRate);

        GraphicsSettingsSnapshot CaptureSnapshot();

        IGraphicsService ApplySnapshot(GraphicsSettingsSnapshot snapshot, bool applyExpensiveChanges = true);

        IGraphicsService Refresh();

        IDisposable BeginBatch();
    }
}
