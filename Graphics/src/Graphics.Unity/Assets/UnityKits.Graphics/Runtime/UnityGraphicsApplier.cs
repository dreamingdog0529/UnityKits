using UnityEngine;

namespace UnityKits.Graphics
{
    /// <inheritdoc cref="IGraphicsApplier"/>
    internal sealed class UnityGraphicsApplier : IGraphicsApplier
    {
        public void ApplyResolution(int width, int height, bool isFullScreen)
        {
            Screen.SetResolution(
                width,
                height,
                isFullScreen ? FullScreenMode.ExclusiveFullScreen : FullScreenMode.Windowed
            );
        }

        public void ApplyQualityLevel(int qualityLevel)
        {
            QualitySettings.SetQualityLevel(qualityLevel, applyExpensiveChanges: true);
        }

        public void ApplyVSync(bool enabled)
        {
            QualitySettings.vSyncCount = enabled ? 1 : 0;
        }

        public void ApplyTargetFrameRate(int targetFrameRate)
        {
            Application.targetFrameRate = targetFrameRate;
        }
    }
}
