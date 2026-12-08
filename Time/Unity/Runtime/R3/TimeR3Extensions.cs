using System;
using R3;

namespace UnityKits.Time
{
    /// <summary>
    /// <see cref="TimeChannel"/> および <see cref="Time{TChannels}"/> の状態変化を R3 の <see cref="Observable{T}"/> として購読する拡張メソッド群です。
    /// </summary>
    public static class TimeR3Extensions
    {
        private static readonly Func<TimeChannel, float> _getScale = static ch => ch.Scale;
        private static readonly Action<TimeChannel, Action<float>> _subscribeScale = static (ch, h) =>
            ch.ScaleChanged += h;
        private static readonly Action<TimeChannel, Action<float>> _unsubscribeScale = static (ch, h) =>
            ch.ScaleChanged -= h;

        private static readonly Func<TimeChannel, float> _getEffectiveScale = static ch => ch.EffectiveScale;
        private static readonly Action<TimeChannel, Action<float>> _subscribeEffectiveScale = static (ch, h) =>
            ch.EffectiveScaleChanged += h;
        private static readonly Action<TimeChannel, Action<float>> _unsubscribeEffectiveScale = static (ch, h) =>
            ch.EffectiveScaleChanged -= h;

        private static readonly Func<TimeChannel, bool> _getIsPaused = static ch => ch.IsPaused;
        private static readonly Action<TimeChannel, Action<bool>> _subscribeIsPaused = static (ch, h) =>
            ch.IsPausedChanged += h;
        private static readonly Action<TimeChannel, Action<bool>> _unsubscribeIsPaused = static (ch, h) =>
            ch.IsPausedChanged -= h;

        private static readonly Func<TimeChannel, bool> _getIsEffectivelyPaused = static ch => ch.IsEffectivelyPaused;
        private static readonly Action<TimeChannel, Action<bool>> _subscribeIsEffectivelyPaused = static (ch, h) =>
            ch.IsEffectivelyPausedChanged += h;
        private static readonly Action<TimeChannel, Action<bool>> _unsubscribeIsEffectivelyPaused = static (ch, h) =>
            ch.IsEffectivelyPausedChanged -= h;

        /// <summary>
        /// チャネルのローカル倍率（<see cref="TimeChannel.Scale"/>）の変化を監視します。
        /// </summary>
        /// <param name="channel">監視対象のチャネル。</param>
        /// <param name="replayCurrent">購読開始時に現在値を即時通知する場合は <see langword="true"/>。</param>
        /// <returns>ローカル倍率を通知する <see cref="Observable{T}"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="channel"/> が <see langword="null"/> の場合。</exception>
        public static Observable<float> ObserveScale(this TimeChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new EventObservable<TimeChannel, float>(
                channel,
                _getScale,
                _subscribeScale,
                _unsubscribeScale,
                replayCurrent
            );
        }

        /// <summary>
        /// チャネルの実効倍率（<see cref="TimeChannel.EffectiveScale"/>）の変化を監視します。
        /// </summary>
        /// <param name="channel">監視対象のチャネル。</param>
        /// <param name="replayCurrent">購読開始時に現在値を即時通知する場合は <see langword="true"/>。</param>
        /// <returns>実効倍率を通知する <see cref="Observable{T}"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="channel"/> が <see langword="null"/> の場合。</exception>
        public static Observable<float> ObserveEffectiveScale(this TimeChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new EventObservable<TimeChannel, float>(
                channel,
                _getEffectiveScale,
                _subscribeEffectiveScale,
                _unsubscribeEffectiveScale,
                replayCurrent
            );
        }

        /// <summary>
        /// チャネルのローカル一時停止状態（<see cref="TimeChannel.IsPaused"/>）の変化を監視します。
        /// </summary>
        /// <param name="channel">監視対象のチャネル。</param>
        /// <param name="replayCurrent">購読開始時に現在値を即時通知する場合は <see langword="true"/>。</param>
        /// <returns>ローカル一時停止状態を通知する <see cref="Observable{T}"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="channel"/> が <see langword="null"/> の場合。</exception>
        public static Observable<bool> ObserveIsPaused(this TimeChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new EventObservable<TimeChannel, bool>(
                channel,
                _getIsPaused,
                _subscribeIsPaused,
                _unsubscribeIsPaused,
                replayCurrent
            );
        }

        /// <summary>
        /// チャネルの実効一時停止状態（<see cref="TimeChannel.IsEffectivelyPaused"/>）の変化を監視します。
        /// </summary>
        /// <param name="channel">監視対象のチャネル。</param>
        /// <param name="replayCurrent">購読開始時に現在値を即時通知する場合は <see langword="true"/>。</param>
        /// <returns>実効一時停止状態を通知する <see cref="Observable{T}"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="channel"/> が <see langword="null"/> の場合。</exception>
        public static Observable<bool> ObserveIsEffectivelyPaused(this TimeChannel channel, bool replayCurrent = true)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            return new EventObservable<TimeChannel, bool>(
                channel,
                _getIsEffectivelyPaused,
                _subscribeIsEffectivelyPaused,
                _unsubscribeIsEffectivelyPaused,
                replayCurrent
            );
        }

        /// <summary>
        /// 全体一時停止状態（<see cref="Time{TChannels}.IsGloballyPaused"/>）の変化を監視します。
        /// </summary>
        /// <typeparam name="TChannels">チャネル定義型。</typeparam>
        /// <param name="time">監視対象の <see cref="Time{TChannels}"/>。</param>
        /// <param name="replayCurrent">購読開始時に現在値を即時通知する場合は <see langword="true"/>。</param>
        /// <returns>全体一時停止状態を通知する <see cref="Observable{T}"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="time"/> が <see langword="null"/> の場合。</exception>
        public static Observable<bool> ObserveIsGloballyPaused<TChannels>(
            this Time<TChannels> time,
            bool replayCurrent = true
        )
            where TChannels : class, ITimeChannelSet, new()
        {
            if (time is null)
            {
                throw new ArgumentNullException(nameof(time));
            }

            return new EventObservable<Time<TChannels>, bool>(
                time,
                GlobalPauseAccessors<TChannels>.Get,
                GlobalPauseAccessors<TChannels>.Subscribe,
                GlobalPauseAccessors<TChannels>.Unsubscribe,
                replayCurrent
            );
        }

        private static class GlobalPauseAccessors<TChannels>
            where TChannels : class, ITimeChannelSet, new()
        {
            public static readonly Func<Time<TChannels>, bool> Get = static t => t.IsGloballyPaused;
            public static readonly Action<Time<TChannels>, Action<bool>> Subscribe = static (t, h) =>
                t.IsGloballyPausedChanged += h;
            public static readonly Action<Time<TChannels>, Action<bool>> Unsubscribe = static (t, h) =>
                t.IsGloballyPausedChanged -= h;
        }
    }
}
