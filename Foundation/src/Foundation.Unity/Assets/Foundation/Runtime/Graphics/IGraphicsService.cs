using System.Collections.Generic;
using R3;
using UnityEngine;

namespace UnityKits.Graphics
{
    /// <summary>永続化は呼び出し側（設定データ）が担い、このサービスは保持と適用だけを行う</summary>
    public interface IGraphicsService
    {
        IReadOnlyList<Resolution> AvailableResolutions { get; }

        IReadOnlyList<string> QualityLevelNames { get; }

        ReadOnlyReactiveProperty<int> ResolutionWidth { get; }

        ReadOnlyReactiveProperty<int> ResolutionHeight { get; }

        ReadOnlyReactiveProperty<bool> IsFullScreen { get; }

        ReadOnlyReactiveProperty<int> QualityLevel { get; }

        ReadOnlyReactiveProperty<bool> VSyncEnabled { get; }

        /// <summary>-1 は制限なし</summary>
        ReadOnlyReactiveProperty<int> TargetFrameRate { get; }

        void SetResolution(int width, int height);

        void SetFullScreen(bool isFullScreen);

        void SetQualityLevel(int qualityLevel);

        void SetVSyncEnabled(bool enabled);

        void SetTargetFrameRate(int targetFrameRate);
    }
}
