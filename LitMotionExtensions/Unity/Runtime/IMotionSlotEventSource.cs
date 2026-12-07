using System;

namespace UnityKits.LitMotionExtensions
{
    /// <summary>
    /// スロットの状態変化イベントを公開する Pure C# 契約。R3 アダプタ等の購読元となる。
    /// </summary>
    /// <typeparam name="TTargetKey">対象識別子の型。</typeparam>
    /// <typeparam name="THandle">モーションハンドルの型。</typeparam>
    public interface IMotionSlotEventSource<TTargetKey, THandle>
        where TTargetKey : IEquatable<TTargetKey>
        where THandle : IEquatable<THandle>
    {
        /// <summary>
        /// 現在レジストリに保持されているエントリ数。
        /// </summary>
        int EntryCount { get; }

        /// <summary>
        /// 新しいモーションがスロットへ登録されたときに発火するイベント。
        /// </summary>
        event Action<MotionSlotEvent<TTargetKey, THandle>>? MotionRegistered;

        /// <summary>
        /// アクティブな前回モーションが新しいモーションで置き換えられたときに発火するイベント。
        /// </summary>
        event Action<MotionSlotEvent<TTargetKey, THandle>>? MotionReplaced;

        /// <summary>
        /// スロット上のモーションがレジストリ操作により停止（キャンセル／完了）されたときに発火するイベント。
        /// </summary>
        event Action<MotionSlotEvent<TTargetKey, THandle>>? MotionStopped;

        /// <summary>
        /// レジストリのエントリ数が変化したときに発火するイベント。
        /// </summary>
        event Action<int>? EntryCountChanged;
    }
}
