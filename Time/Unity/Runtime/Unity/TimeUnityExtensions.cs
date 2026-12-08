using System;

namespace UnityKits.Time
{
    /// <summary>
    /// <see cref="Time{TChannels}"/> を Unity の PlayerLoop へ接続するための拡張メソッド群です。
    /// </summary>
    public static class TimeUnityExtensions
    {
        private const float MinDeltaTime = 0f;

        /// <summary>
        /// 指定した <see cref="Time{TChannels}"/> を Unity の <c>Update</c> PlayerLoop 先頭へ登録し、毎フレーム自動更新します。
        /// </summary>
        /// <typeparam name="TChannels">チャネル定義型。</typeparam>
        /// <param name="time">接続対象の <see cref="Time{TChannels}"/>。</param>
        /// <param name="maxDeltaTime">1 フレームあたりに適用する非スケール経過時間の上限（秒）。既定は <see cref="float.PositiveInfinity"/>。</param>
        /// <returns>破棄すると PlayerLoop からの自動更新を解除するハンドル。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="time"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDeltaTime"/> が負数または <see cref="float.NaN"/> の場合。</exception>
        /// <exception cref="InvalidOperationException">同一の <paramref name="time"/> インスタンスが既に接続済み、または Unity の <c>Update</c> PlayerLoopSystem が見つからない場合。</exception>
        public static IDisposable AttachToPlayerLoop<TChannels>(
            this Time<TChannels> time,
            float maxDeltaTime = float.PositiveInfinity
        )
            where TChannels : class, ITimeChannelSet, new()
        {
            if (time is null)
            {
                throw new ArgumentNullException(nameof(time));
            }

            if (float.IsNaN(maxDeltaTime) || maxDeltaTime < MinDeltaTime)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxDeltaTime),
                    maxDeltaTime,
                    "Max delta time must be a non-negative number or positive infinity."
                );
            }

            return TimePlayerLoopDriver.Attach(time, maxDeltaTime);
        }
    }
}
