#nullable enable
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope.Navigation
{
    /// <summary>
    /// 画面の中から使う遷移の受け口。ライフサイクルコールバックの中では、
    /// 遷移の完了を待つ通常のメソッドは使えず、Post 系で予約だけができる
    /// </summary>
    public interface IScreenNavigation
    {
        UniTask PushAsync(Route route, CancellationToken cancellationToken = default);

        UniTask ReplaceAsync(Route route, CancellationToken cancellationToken = default);

        UniTask ResetAsync(Route route, CancellationToken cancellationToken = default);

        UniTask BackAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// 結果を返す画面を開き、閉じるまで待って結果を受け取る。
        /// 答えずに閉じられた場合は <see cref="System.OperationCanceledException"/> になる
        /// </summary>
        UniTask<TResult> InvokeAsync<TResult>(Route<TResult> route, CancellationToken cancellationToken = default);

        /// <summary>結果を持たない画面を呼び出しとして開き、閉じるまで待つ</summary>
        UniTask InvokeAsync(Route route, CancellationToken cancellationToken = default);

        /// <summary>今の遷移が終わった後に Push する。ライフサイクルコールバックの中から使える</summary>
        void PostPush(Route route);

        /// <summary>今の遷移が終わった後に Replace する。ライフサイクルコールバックの中から使える</summary>
        void PostReplace(Route route);

        /// <summary>今の遷移が終わった後に Reset する。ライフサイクルコールバックの中から使える</summary>
        void PostReset(Route route);

        /// <summary>今の遷移が終わった後に Back する。ライフサイクルコールバックの中から使える</summary>
        void PostBack();
    }
}
