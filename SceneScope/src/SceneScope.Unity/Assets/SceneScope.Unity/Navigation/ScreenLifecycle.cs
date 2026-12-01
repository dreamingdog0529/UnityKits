#nullable enable
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope.Navigation
{
    /// <summary>
    /// 画面インスタンスの生成と破棄に付随するコールバック。
    /// 型付きの契約は <see cref="IScreenLifecycleHandler{TRoute}"/> と
    /// <see cref="IScreenLifecycleHandler{TRoute, TResult}"/> を見る
    /// </summary>
    public interface IScreenLifecycleHandler
    {
        /// <summary>インスタンスが作られた直後に1回だけ呼ばれる。安定した依存の初期化はここで行う</summary>
        UniTask InitializeAsync(ScreenInitializationContext context, CancellationToken cancellationToken);

        /// <summary>
        /// インスタンスが解放される直前に呼ばれる。残っている画面固有の処理を終える場所で、
        /// 所有リソースの解放そのものは <see cref="ScreenLifetime"/> がこの後に行う
        /// </summary>
        UniTask TerminateAsync(CancellationToken cancellationToken);
    }

    /// <summary>結果を返さない画面のライフサイクル</summary>
    public interface IScreenLifecycleHandler<TRoute> : IScreenLifecycleHandler
        where TRoute : Route
    {
        /// <summary>
        /// 画面が前面に出る前に、ルートの入力で表示を整える。戻りで再構築された場合は
        /// <see cref="ScreenPreparationContext.SavedState"/> に離脱時に覚えた状態が入る
        /// </summary>
        UniTask PrepareAsync(TRoute route, ScreenPreparationContext context, CancellationToken cancellationToken);

        /// <summary>
        /// 前面期間の開始。操作の購読はここで張り、<see cref="DeactivateAsync"/> で外す。
        /// このコールバックの中から遷移の完了を待ってはいけない
        /// </summary>
        UniTask ActivateAsync(TRoute route, ScreenActivityContext context, CancellationToken cancellationToken);

        /// <summary>前面期間の終了。ビューや依存を壊す場所ではない</summary>
        UniTask DeactivateAsync(CancellationToken cancellationToken);
    }

    /// <summary>結果を返す画面のライフサイクル</summary>
    public interface IScreenLifecycleHandler<TRoute, TResult> : IScreenLifecycleHandler
        where TRoute : Route<TResult>
    {
        /// <summary>
        /// 画面が前面に出る前に、ルートの入力で表示を整える。戻りで再構築された場合は
        /// <see cref="ScreenPreparationContext.SavedState"/> に離脱時に覚えた状態が入る
        /// </summary>
        UniTask PrepareAsync(TRoute route, ScreenPreparationContext context, CancellationToken cancellationToken);

        /// <summary>
        /// 前面期間の開始。結果の提出は <see cref="ScreenActivityContext{TResult}.Call"/> から行う。
        /// このコールバックの中から遷移の完了を待ってはいけない
        /// </summary>
        UniTask ActivateAsync(TRoute route, ScreenActivityContext<TResult> context, CancellationToken cancellationToken);

        /// <summary>前面期間の終了。ビューや依存を壊す場所ではない</summary>
        UniTask DeactivateAsync(CancellationToken cancellationToken);
    }

    /// <summary>
    /// 画面を離れるときに、その訪問の状態を覚えておくための任意の契約。
    /// 戻りで再構築されたとき、覚えた値は <see cref="ScreenPreparationContext.SavedState"/> に渡る
    /// </summary>
    public interface IScreenStateCapture
    {
        object? CaptureState();
    }
}
