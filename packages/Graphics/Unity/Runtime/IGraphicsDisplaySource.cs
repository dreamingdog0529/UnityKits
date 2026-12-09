using System.Collections.Generic;

namespace UnityKits.Graphics
{
    public interface IGraphicsDisplaySource
    {
        DisplayResolution CurrentResolution { get; }

        DisplayFullScreenMode CurrentFullScreenMode { get; }

        IReadOnlyList<DisplayResolution> AvailableResolutions { get; }

        IReadOnlyList<string> QualityLevelNames { get; }

        int CurrentQualityLevel { get; }

        int CurrentVSyncCount { get; }

        int CurrentTargetFrameRate { get; }
    }
}
