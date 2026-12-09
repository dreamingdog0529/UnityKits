using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Lifecycle
{
    /// <summary>
    /// アプリケーションのポーズ・フォーカス・低メモリ・終了状態の読み取りと通知購読インターフェース
    /// </summary>
    public interface IAppLifecycle
    {
        /// <summary>
        /// アプリケーションが一時停止中かどうか
        /// </summary>
        bool IsPaused { get; }

        /// <summary>
        /// アプリケーションがフォーカスを持っているかどうか
        /// </summary>
        bool IsFocused { get; }

        /// <summary>
        /// アプリケーションが終了処理に入っているかどうか
        /// </summary>
        bool IsQuitting { get; }

        /// <summary>
        /// 一時停止しておらずフォーカスがあり終了処理にも入っていないアクティブ状態かどうか
        /// </summary>
        bool IsActive { get; }

        /// <summary>
        /// アプリケーション終了通知に連動してキャンセルされるトークン
        /// </summary>
        CancellationToken QuittingToken { get; }

        /// <summary>
        /// 一時停止状態が変化したときの通知イベント
        /// </summary>
        event Action<bool>? IsPausedChanged;

        /// <summary>
        /// フォーカス状態が変化したときの通知イベント
        /// </summary>
        event Action<bool>? IsFocusedChanged;

        /// <summary>
        /// 低メモリ警告が発生したときの通知イベント
        /// </summary>
        event Action? LowMemory;

        /// <summary>
        /// アプリケーション終了が通知されたときのイベント
        /// </summary>
        event Action? Quitting;

        /// <summary>
        /// アプリケーションの終了通知を待機するタスクの取得
        /// </summary>
        /// <param name="cancellationToken">待機をキャンセルするためのトークン</param>
        /// <returns>終了通知で完了するタスク</returns>
        Task WaitForQuitAsync(CancellationToken cancellationToken = default);
    }
}
