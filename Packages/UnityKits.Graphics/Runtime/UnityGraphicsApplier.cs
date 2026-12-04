using UnityEngine;

namespace UnityKits.Graphics
{
    internal sealed class UnityGraphicsApplier : IGraphicsApplier
    {
        private const int VSyncEnabledCount = 1;
        private const int VSyncDisabledCount = 0;

        public void ApplyResolution(int width, int height, bool isFullScreen)
        {
            Screen.SetResolution(width, height, isFullScreen ? FullScreenMode.ExclusiveFullScreen : FullScreenMode.Windowed);
        }

        public void ApplyQualityLevel(int qualityLevel)
        {
            QualitySettings.SetQualityLevel(qualityLevel, applyExpensiveChanges: true);
        }

        public void ApplyVSync(bool enabled)
        {
            QualitySettings.vSyncCount = enabled ? VSyncEnabledCount : VSyncDisabledCount;
        }

        public void ApplyTargetFrameRate(int targetFrameRate)
        {
            Application.targetFrameRate = targetFrameRate;
        }
    }
}
