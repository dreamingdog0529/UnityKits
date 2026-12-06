using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Graphics
{
    internal sealed class UnityGraphicsDisplaySource : IGraphicsDisplaySource
    {
        // Screen.width / height は実際のウィンドウ寸法。Screen.currentResolution は
        // ディスプレイ解像度を表し、ウィンドウ表示ではウィンドウ寸法と異なる
        public int CurrentWidth => Screen.width;

        public int CurrentHeight => Screen.height;

        public bool IsFullScreen => Screen.fullScreen;

        public IReadOnlyList<Resolution> AvailableResolutions => BuildAvailableResolutions();

        private static List<Resolution> BuildAvailableResolutions()
        {
            var rawResolutions = Screen.resolutions;
            var initialCapacity = rawResolutions.Length > 0 ? rawResolutions.Length : 1;
            var seen = new HashSet<(int Width, int Height)>(initialCapacity);
            var resolutions = new List<Resolution>(initialCapacity);

            for (var i = 0; i < rawResolutions.Length; i++)
            {
                var resolution = rawResolutions[i];
                if (seen.Add((resolution.width, resolution.height)))
                {
                    resolutions.Add(resolution);
                }
            }

            if (resolutions.Count == 0)
            {
                resolutions.Add(Screen.currentResolution);
            }

            resolutions.Sort((a, b) => ((long)a.width * a.height).CompareTo((long)b.width * b.height));
            return resolutions;
        }
    }
}
