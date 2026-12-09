using System;
using Microsoft.Extensions.Logging;
using R3;

namespace UnityKits.Logging
{
    /// <summary>
    /// <see cref="LogBuffer"/> および <see cref="LogLevelFilter"/> を R3 の <see cref="Observable{T}"/> として購読するための拡張メソッド群。
    /// </summary>
    public static class LoggingR3Extensions
    {
        /// <summary>
        /// <see cref="LogBuffer.Added"/> イベントを購読する <see cref="Observable{T}"/> を返します。
        /// </summary>
        /// <param name="buffer">監視対象のログバッファ。</param>
        /// <returns>ログ追加ごとに <see cref="LogEntry"/> を通知する <see cref="Observable{T}"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="buffer"/> が <see langword="null"/> の場合。</exception>
        public static Observable<LogEntry> ObserveAdded(this LogBuffer buffer)
        {
            if (buffer is null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            return new LogBufferAddedObservable(buffer);
        }

        /// <summary>
        /// <see cref="LogBuffer.Cleared"/> イベントを購読する <see cref="Observable{T}"/> を返します。
        /// </summary>
        /// <param name="buffer">監視対象のログバッファ。</param>
        /// <returns>バッファがクリアされるたびに <see cref="Unit"/> を通知する <see cref="Observable{T}"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="buffer"/> が <see langword="null"/> の場合。</exception>
        public static Observable<Unit> ObserveCleared(this LogBuffer buffer)
        {
            if (buffer is null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            return new LogBufferClearedObservable(buffer);
        }

        /// <summary>
        /// <see cref="LogLevelFilter.MinimumLevel"/> の変化を購読する <see cref="Observable{T}"/> を返します。
        /// </summary>
        /// <param name="filter">監視対象のレベルフィルタ。</param>
        /// <param name="replayCurrent">購読開始時に現在の最小レベルを即時通知する場合は <see langword="true"/>。</param>
        /// <returns>最小ログレベルの変更を通知する <see cref="Observable{T}"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="filter"/> が <see langword="null"/> の場合。</exception>
        public static Observable<LogLevel> ObserveMinimumLevel(this LogLevelFilter filter, bool replayCurrent = true)
        {
            if (filter is null)
            {
                throw new ArgumentNullException(nameof(filter));
            }

            return new LogLevelFilterMinimumLevelObservable(filter, replayCurrent);
        }

        /// <summary>
        /// <see cref="LogLevelFilter.Changed"/> イベントを購読する <see cref="Observable{T}"/> を返します。
        /// </summary>
        /// <param name="filter">監視対象のレベルフィルタ。</param>
        /// <returns>フィルタ設定が変更されるたびに <see cref="Unit"/> を通知する <see cref="Observable{T}"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="filter"/> が <see langword="null"/> の場合。</exception>
        public static Observable<Unit> ObserveChanged(this LogLevelFilter filter)
        {
            if (filter is null)
            {
                throw new ArgumentNullException(nameof(filter));
            }

            return new LogLevelFilterChangedObservable(filter);
        }
    }
}
