using System;
using R3;

namespace UnityKits.Lifecycle.R3
{
    /// <summary>
    /// <see cref="IAppLifecycle"/> の状態変化とイベントを R3 の <see cref="Observable{T}"/> として購読する拡張メソッド群
    /// </summary>
    public static class AppLifecycleR3Extensions
    {
        /// <summary>
        /// 一時停止状態の変化を通知する <see cref="Observable{T}"/> の取得
        /// </summary>
        /// <param name="lifecycle">購読対象のライフサイクル</param>
        /// <param name="replayCurrent">購読開始時に現在値を即時発行するかどうか</param>
        /// <returns>一時停止状態を流すオブザーバブル</returns>
        public static Observable<bool> ObserveIsPaused(this IAppLifecycle lifecycle, bool replayCurrent = true)
        {
            if (lifecycle is null)
            {
                throw new ArgumentNullException(nameof(lifecycle));
            }

            return new IsPausedObservable(lifecycle, replayCurrent);
        }

        /// <summary>
        /// フォーカス状態の変化を通知する <see cref="Observable{T}"/> の取得
        /// </summary>
        /// <param name="lifecycle">購読対象のライフサイクル</param>
        /// <param name="replayCurrent">購読開始時に現在値を即時発行するかどうか</param>
        /// <returns>フォーカス状態を流すオブザーバブル</returns>
        public static Observable<bool> ObserveIsFocused(this IAppLifecycle lifecycle, bool replayCurrent = true)
        {
            if (lifecycle is null)
            {
                throw new ArgumentNullException(nameof(lifecycle));
            }

            return new IsFocusedObservable(lifecycle, replayCurrent);
        }

        /// <summary>
        /// 低メモリ警告イベントを通知する <see cref="Observable{T}"/> の取得
        /// </summary>
        /// <param name="lifecycle">購読対象のライフサイクル</param>
        /// <returns>低メモリ警告のたびに発行されるオブザーバブル</returns>
        public static Observable<Unit> ObserveLowMemory(this IAppLifecycle lifecycle)
        {
            if (lifecycle is null)
            {
                throw new ArgumentNullException(nameof(lifecycle));
            }

            return new LowMemoryObservable(lifecycle);
        }

        /// <summary>
        /// アプリケーション終了イベントを1回通知して完了する <see cref="Observable{T}"/> の取得
        /// </summary>
        /// <param name="lifecycle">購読対象のライフサイクル</param>
        /// <param name="replayCurrent">既に終了済みの場合に購読開始時に値を発行するかどうか</param>
        /// <returns>終了通知後に完了するオブザーバブル</returns>
        public static Observable<Unit> ObserveQuitting(this IAppLifecycle lifecycle, bool replayCurrent = true)
        {
            if (lifecycle is null)
            {
                throw new ArgumentNullException(nameof(lifecycle));
            }

            return new QuittingObservable(lifecycle, replayCurrent);
        }
    }
}
