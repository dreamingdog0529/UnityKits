using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Graphics.Unity
{
    public sealed class UnityGraphicsDisplaySource : IGraphicsDisplaySource
    {
        // Screen.width / height は実際のウィンドウ寸法。Screen.currentResolution は
        // ディスプレイ解像度を表し、ウィンドウ表示ではウィンドウ寸法と異なる。
        public DisplayResolution CurrentResolution
        {
            get
            {
                var current = Screen.currentResolution;
                var refreshRate = current.refreshRateRatio.ToDisplayRefreshRate();

                if (Screen.width > 0 && Screen.height > 0)
                {
                    return new DisplayResolution(Screen.width, Screen.height, refreshRate);
                }

                if (current.width > 0 && current.height > 0)
                {
                    return new DisplayResolution(current.width, current.height, refreshRate);
                }

                return new DisplayResolution(1, 1, refreshRate);
            }
        }

        public DisplayFullScreenMode CurrentFullScreenMode => Screen.fullScreenMode.ToDisplayFullScreenMode();

        public IReadOnlyList<DisplayResolution> AvailableResolutions
        {
            get
            {
                var raw = Screen.resolutions;
                var list = new List<DisplayResolution>(raw.Length > 0 ? raw.Length : 1);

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
                    var current = Screen.currentResolution;
                    if (current.width > 0 && current.height > 0)
                    {
                        list.Add(current.ToDisplayResolution());
                    }
                    else
                    {
                        list.Add(CurrentResolution);
                    }
                }

                return list;
            }
        }

        public IReadOnlyList<string> QualityLevelNames => QualitySettings.names;

        public int CurrentQualityLevel => QualitySettings.GetQualityLevel();

        public int CurrentVSyncCount => QualitySettings.vSyncCount;

        public int CurrentTargetFrameRate => Application.targetFrameRate;
    }
}
