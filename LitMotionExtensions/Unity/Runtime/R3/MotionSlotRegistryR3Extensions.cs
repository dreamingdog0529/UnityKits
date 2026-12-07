using System;
using R3;

namespace UnityKits.LitMotionExtensions
{
    /// <summary>
    /// <see cref="IMotionSlotEventSource{TTargetKey, THandle}"/> に対する R3 購読拡張メソッド群。
    /// </summary>
    public static class MotionSlotRegistryR3Extensions
    {
        /// <summary>
        /// モーション登録イベントを <see cref="Observable{T}"/> として購読する。
        /// </summary>
        public static Observable<MotionSlotEvent<TTargetKey, THandle>> ObserveMotionRegistered<TTargetKey, THandle>(
            this IMotionSlotEventSource<TTargetKey, THandle> source
        )
            where TTargetKey : IEquatable<TTargetKey>
            where THandle : IEquatable<THandle>
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            return new MotionRegisteredObservable<TTargetKey, THandle>(source);
        }

        /// <summary>
        /// モーション置換イベントを <see cref="Observable{T}"/> として購読する。
        /// </summary>
        public static Observable<MotionSlotEvent<TTargetKey, THandle>> ObserveMotionReplaced<TTargetKey, THandle>(
            this IMotionSlotEventSource<TTargetKey, THandle> source
        )
            where TTargetKey : IEquatable<TTargetKey>
            where THandle : IEquatable<THandle>
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            return new MotionReplacedObservable<TTargetKey, THandle>(source);
        }

        /// <summary>
        /// モーション停止イベントを <see cref="Observable{T}"/> として購読する。
        /// </summary>
        public static Observable<MotionSlotEvent<TTargetKey, THandle>> ObserveMotionStopped<TTargetKey, THandle>(
            this IMotionSlotEventSource<TTargetKey, THandle> source
        )
            where TTargetKey : IEquatable<TTargetKey>
            where THandle : IEquatable<THandle>
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            return new MotionStoppedObservable<TTargetKey, THandle>(source);
        }

        /// <summary>
        /// レジストリのエントリ数変化を <see cref="Observable{T}"/> として購読する。
        /// </summary>
        public static Observable<int> ObserveEntryCount<TTargetKey, THandle>(
            this IMotionSlotEventSource<TTargetKey, THandle> source,
            bool replayCurrent = true
        )
            where TTargetKey : IEquatable<TTargetKey>
            where THandle : IEquatable<THandle>
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            return new EntryCountObservable<TTargetKey, THandle>(source, replayCurrent);
        }
    }
}
