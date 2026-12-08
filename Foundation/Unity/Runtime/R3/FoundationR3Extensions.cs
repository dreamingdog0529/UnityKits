using System;
using System.Threading;
using R3;

namespace UnityKits.Foundation.Progress
{
    /// <summary>
    /// <see cref="CompositeProgress"/> に対する R3 向け拡張メソッドを提供する。
    /// </summary>
    public static class CompositeProgressR3Extensions
    {
        /// <summary>
        /// <see cref="CompositeProgress"/> の進捗変化を <see cref="Observable{T}"/> として購読する。
        /// </summary>
        /// <param name="progress">購読対象の <see cref="CompositeProgress"/>。</param>
        /// <param name="replayCurrent">購読開始時に現在の進捗値を即時通知するかどうか。既定値は <see langword="true"/>。</param>
        /// <returns>進捗値（0〜1）を通知する <see cref="Observable{T}"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="progress"/> が <see langword="null"/> の場合。</exception>
        public static Observable<float> ObserveProgress(this CompositeProgress progress, bool replayCurrent = true)
        {
            if (progress is null)
            {
                throw new ArgumentNullException(nameof(progress));
            }

            return new ProgressObservable(progress, replayCurrent);
        }
    }
}

namespace UnityKits.Foundation.Threading
{
    /// <summary>
    /// <see cref="ReusableCancellationTokenSource"/> に対する R3 向け拡張メソッドを提供する。
    /// </summary>
    public static class ReusableCancellationTokenSourceR3Extensions
    {
        /// <summary>
        /// <see cref="ReusableCancellationTokenSource"/> の世代切り替えを <see cref="Observable{T}"/> として購読する。
        /// </summary>
        /// <param name="source">購読対象の <see cref="ReusableCancellationTokenSource"/>。</param>
        /// <param name="replayCurrent">購読開始時に現在世代の <see cref="CancellationToken"/> を即時通知するかどうか。既定値は <see langword="true"/>。</param>
        /// <returns>各世代の <see cref="CancellationToken"/> を通知する <see cref="Observable{T}"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="source"/> が <see langword="null"/> の場合。</exception>
        public static Observable<CancellationToken> ObserveGeneration(
            this ReusableCancellationTokenSource source,
            bool replayCurrent = true
        )
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            return new GenerationObservable(source, replayCurrent);
        }
    }
}
