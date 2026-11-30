namespace UnityKits.Graphics
{
    /// <summary>
    /// グラフィック設定値を Unity のランタイム API へ実際に適用する部分。
    /// 設定値の保持・検証は <see cref="GraphicsService"/> が担い、こちらは適用だけを行う。
    /// 差し替えることで、適用の行き先を変えたり、テストで適用内容だけを検証したりできる。
    /// </summary>
    public interface IGraphicsApplier
    {
        void ApplyResolution(int width, int height, bool isFullScreen);

        /// <summary>画質レベルを適用する。URP アセットの連動は Unity 標準の品質レベル切り替えに従う</summary>
        void ApplyQualityLevel(int qualityLevel);

        void ApplyVSync(bool enabled);

        /// <summary>フレームレート上限を適用する。-1 は制限なし</summary>
        void ApplyTargetFrameRate(int targetFrameRate);
    }
}
