using System;

namespace UnityKits.LitMotionExtensions
{
    /// <summary>
    /// スロットに登録されていたモーションが停止した理由。
    /// </summary>
    public enum MotionStopReason
    {
        /// <summary>
        /// 別のモーションによる置き換えでキャンセルされた。
        /// </summary>
        ReplacedByCancel = 0,

        /// <summary>
        /// 別のモーションによる置き換えで完了させられた。
        /// </summary>
        ReplacedByComplete = 1,

        /// <summary>
        /// 明示的なキャンセル操作により停止した。
        /// </summary>
        Canceled = 2,

        /// <summary>
        /// 明示的な完了操作により停止した。
        /// </summary>
        Completed = 3,
    }

    /// <summary>
    /// スロットへの登録・置換・停止を通知する値型イベントペイロード。
    /// </summary>
    /// <typeparam name="TTargetKey">対象識別子の型。</typeparam>
    /// <typeparam name="THandle">モーションハンドルの型。</typeparam>
    public readonly struct MotionSlotEvent<TTargetKey, THandle> : IEquatable<MotionSlotEvent<TTargetKey, THandle>>
        where TTargetKey : IEquatable<TTargetKey>
        where THandle : IEquatable<THandle>
    {
        public MotionSlotEvent(
            TTargetKey targetKey,
            MotionProperty property,
            THandle handle,
            THandle previousHandle = default!,
            MotionStopReason? stopReason = null
        )
        {
            TargetKey = targetKey;
            Property = property;
            Handle = handle;
            PreviousHandle = previousHandle;
            StopReason = stopReason;
        }

        /// <summary>
        /// 対象キー。
        /// </summary>
        public TTargetKey TargetKey { get; }

        /// <summary>
        /// プロパティ識別子。
        /// </summary>
        public MotionProperty Property { get; }

        /// <summary>
        /// イベントの主対象ハンドル（登録・置換時は新ハンドル、停止時は停止したハンドル）。
        /// </summary>
        public THandle Handle { get; }

        /// <summary>
        /// 置換イベント時の前回ハンドル（置換以外は既定値）。
        /// </summary>
        public THandle PreviousHandle { get; }

        /// <summary>
        /// 停止または置換の理由（単純登録時は <see langword="null"/>）。
        /// </summary>
        public MotionStopReason? StopReason { get; }

        /// <inheritdoc />
        public bool Equals(MotionSlotEvent<TTargetKey, THandle> other)
        {
            return TargetKey.Equals(other.TargetKey)
                && Property.Equals(other.Property)
                && Handle.Equals(other.Handle)
                && PreviousHandle.Equals(other.PreviousHandle)
                && StopReason == other.StopReason;
        }

        /// <inheritdoc />
        public override bool Equals(object? obj)
        {
            return obj is MotionSlotEvent<TTargetKey, THandle> other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return HashCode.Combine(TargetKey, Property, Handle, PreviousHandle, StopReason);
        }

        public static bool operator ==(
            MotionSlotEvent<TTargetKey, THandle> left,
            MotionSlotEvent<TTargetKey, THandle> right
        )
        {
            return left.Equals(right);
        }

        public static bool operator !=(
            MotionSlotEvent<TTargetKey, THandle> left,
            MotionSlotEvent<TTargetKey, THandle> right
        )
        {
            return !left.Equals(right);
        }
    }
}
