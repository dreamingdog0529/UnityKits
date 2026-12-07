using UnityEngine;

namespace UnityKits.Graphics.Unity
{
    public sealed class UnityGraphicsApplier : IGraphicsApplier
    {
        public void ApplyResolution(DisplayResolution resolution, DisplayFullScreenMode fullScreenMode)
        {
            var unityMode = fullScreenMode.ToUnity();
            if (resolution.RefreshRate.IsSpecified)
            {
                Screen.SetResolution(resolution.Width, resolution.Height, unityMode, resolution.RefreshRate.ToUnity());
            }
            else
            {
                Screen.SetResolution(resolution.Width, resolution.Height, unityMode);
            }
        }

        public void ApplyQualityLevel(int qualityLevel, bool applyExpensiveChanges = true)
        {
            QualitySettings.SetQualityLevel(qualityLevel, applyExpensiveChanges);
        }

        public void ApplyVSyncCount(int vSyncCount)
        {
            QualitySettings.vSyncCount = vSyncCount;
        }

        public void ApplyTargetFrameRate(int targetFrameRate)
        {
            Application.targetFrameRate = targetFrameRate;
        }
    }
}
