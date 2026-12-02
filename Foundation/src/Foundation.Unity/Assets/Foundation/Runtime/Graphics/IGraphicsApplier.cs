namespace UnityKits.Foundation.Graphics
{
    public interface IGraphicsApplier
    {
        void ApplyResolution(int width, int height, bool isFullScreen);

        void ApplyQualityLevel(int qualityLevel);

        void ApplyVSync(bool enabled);

        void ApplyTargetFrameRate(int targetFrameRate);
    }
}
