using System.Collections.Generic;
using R3;
using UnityEngine;

namespace UnityKits.Graphics
{
    public interface IGraphicsService
    {
        IReadOnlyList<Resolution> AvailableResolutions { get; }

        IReadOnlyList<string> QualityLevelNames { get; }

        ReadOnlyReactiveProperty<int> ResolutionWidth { get; }

        ReadOnlyReactiveProperty<int> ResolutionHeight { get; }

        ReadOnlyReactiveProperty<bool> IsFullScreen { get; }

        ReadOnlyReactiveProperty<int> QualityLevel { get; }

        ReadOnlyReactiveProperty<bool> VSyncEnabled { get; }

        ReadOnlyReactiveProperty<int> TargetFrameRate { get; }

        void SetResolution(int width, int height);

        void SetFullScreen(bool isFullScreen);

        void SetQualityLevel(int qualityLevel);

        void SetVSyncEnabled(bool enabled);

        void SetTargetFrameRate(int targetFrameRate);
    }
}
