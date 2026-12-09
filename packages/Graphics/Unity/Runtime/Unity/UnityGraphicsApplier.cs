using System;
using UnityEngine;

namespace UnityKits.Graphics
{
    public sealed class UnityGraphicsApplier : IGraphicsApplier
    {
        private const int MinQualityLevel = 0;

        public void ApplyResolution(DisplayResolution resolution, DisplayFullScreenMode fullScreenMode)
        {
            if (resolution.Width <= 0 || resolution.Height <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(resolution),
                    resolution,
                    "Resolution width and height must be positive."
                );
            }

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
            if (qualityLevel < MinQualityLevel)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(qualityLevel),
                    qualityLevel,
                    "Quality level must be non-negative."
                );
            }

            QualitySettings.SetQualityLevel(qualityLevel, applyExpensiveChanges);
        }

        public void ApplyVSyncCount(int vSyncCount)
        {
            if (vSyncCount < GraphicsService.MinVSyncCount || vSyncCount > GraphicsService.MaxVSyncCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(vSyncCount),
                    vSyncCount,
                    "VSync count must be within the valid range."
                );
            }

            QualitySettings.vSyncCount = vSyncCount;
        }

        public void ApplyTargetFrameRate(int targetFrameRate)
        {
            if (targetFrameRate < GraphicsService.UnlimitedFrameRate)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(targetFrameRate),
                    targetFrameRate,
                    "Target frame rate must be unlimited (-1) or non-negative."
                );
            }

            Application.targetFrameRate = targetFrameRate;
        }
    }
}
