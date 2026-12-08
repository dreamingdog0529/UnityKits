using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Graphics
{
    public sealed class UnityGraphicsDisplaySource : IGraphicsDisplaySource
    {
        private const int FallbackResolutionWidth = 1;
        private const int FallbackResolutionHeight = 1;

        private string[]? _qualityLevelNames;

        // Screen.width / height は実際のウィンドウ寸法。Screen.currentResolution は
        // ディスプレイ解像度を表し、ウィンドウ表示ではウィンドウ寸法と異なる。
        public DisplayResolution CurrentResolution
        {
            get
            {
                var current = Screen.currentResolution;
                var refreshRate = current.refreshRateRatio.ToDisplayRefreshRate();

                var width = Screen.width;
                var height = Screen.height;
                if (width > 0 && height > 0)
                {
                    return new DisplayResolution(width, height, refreshRate);
                }

                if (current.width > 0 && current.height > 0)
                {
                    return new DisplayResolution(current.width, current.height, refreshRate);
                }

                return new DisplayResolution(FallbackResolutionWidth, FallbackResolutionHeight, refreshRate);
            }
        }

        public DisplayFullScreenMode CurrentFullScreenMode => Screen.fullScreenMode.ToDisplayFullScreenMode();

        public IReadOnlyList<DisplayResolution> AvailableResolutions
        {
            get
            {
                var raw = Screen.resolutions;
                if (raw == null || raw.Length == 0)
                {
                    return new[] { GetFallbackResolution() };
                }

                var list = new List<DisplayResolution>(raw.Length);

                for (var i = 0; i < raw.Length; i++)
                {
                    var r = raw[i];
                    if (r.width > 0 && r.height > 0)
                    {
                        list.Add(r.ToDisplayResolution());
                    }
                }

                if (list.Count == 0)
                {
                    list.Add(GetFallbackResolution());
                }

                return list;
            }
        }

        public IReadOnlyList<string> QualityLevelNames =>
            _qualityLevelNames ??= QualitySettings.names ?? Array.Empty<string>();

        public int CurrentQualityLevel => QualitySettings.GetQualityLevel();

        public int CurrentVSyncCount => QualitySettings.vSyncCount;

        public int CurrentTargetFrameRate => Application.targetFrameRate;

        private DisplayResolution GetFallbackResolution()
        {
            var current = Screen.currentResolution;
            return current.width > 0 && current.height > 0 ? current.ToDisplayResolution() : CurrentResolution;
        }
    }
}
