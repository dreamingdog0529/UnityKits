namespace UnityKits.Graphics
{
    public interface IGraphicsApplier
    {
        void ApplyResolution(DisplayResolution resolution, DisplayFullScreenMode fullScreenMode);

        void ApplyQualityLevel(int qualityLevel, bool applyExpensiveChanges = true);

        void ApplyVSyncCount(int vSyncCount);

        void ApplyTargetFrameRate(int targetFrameRate);
    }
}
