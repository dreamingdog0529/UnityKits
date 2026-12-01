using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope.Navigation
{
    /// <summary>
    /// 画面の履歴を管理するナビゲーター。シーンの管理は SceneScope 本体の
    /// ISceneNavigator の担当で、こちらはシーンの中の画面を扱う
    /// </summary>
    /// <remarks>
    /// 遷移の確定と例外の関係は SceneScope の Navigator と同じで、ライフサイクル
    /// コールバックが例外を投げると操作自体は例外で終わるが、既に適用された状態の
    /// 変更はそのまま残る。ライフサイクルコールバックの中から遷移を始めることは
    /// できず、再入を検出して <see cref="System.InvalidOperationException"/> になる。
    /// コールバックの中から遷移したい場合は Post 系を使う
    /// </remarks>
    public interface IScreenNavigator : IScreenNavigation
    {
        /// <summary>履歴に積まれている画面の数</summary>
        int Depth { get; }

        bool CanGoBack { get; }

        /// <summary>一番上の画面のルート。履歴が空の場合は null</summary>
        Route? Current { get; }

        /// <summary>履歴のルートを下から上の順に並べたもの</summary>
        IReadOnlyList<Route> History { get; }

        /// <summary>遷移の途中かどうか。この間、画面への入力は成立しない前提で扱う</summary>
        bool IsTransitioning { get; }

        /// <see cref="IsTransitioning"/> の変化を流すストリームで、今の値も一緒に持っている
        IReadOnlyAsyncReactiveProperty<bool> IsTransitioningState { get; }

        /// <summary>戻れる場合は戻って true、戻り先がない場合は何もせず false を返す</summary>
        UniTask<bool> TryBackAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// 戻る入力を画面側で処理する。一番上の画面が <see cref="IScreenBackInputHandler"/> を
        /// 実装していれば先に聞き、<see cref="ScreenBackInputResult.Consumed"/> なら何も
        /// 遷移せず true を返す。そうでなければ通常の戻る動作を行い、履歴が1つだけでも
        /// 一番上が Invoke のエントリなら閉じる。何も処理できなければ false を返す。
        /// シーン側の戻る入力の入口から呼ばれる想定の操作で、アプリが直接呼ぶ入口は
        /// シーン側にある
        /// </summary>
        UniTask<bool> TryHandleBackInputAsync(CancellationToken cancellationToken = default);

        /// <summary>一番上の画面のインスタンスを作り直し、同じルートで準備し直す</summary>
        UniTask ReloadAsync(CancellationToken cancellationToken = default);

        /// <summary>今表示されているシートのルート。なければ null</summary>
        Route? ActiveSheet { get; }

        /// <summary>登録されているシートのルートを登録順に並べたもの</summary>
        IReadOnlyList<Route> Sheets { get; }

        /// <summary>
        /// シートを登録し、インスタンスを1回だけ作って隠れた状態で用意する。
        /// シートは履歴に入らず、戻る操作の対象にもならない
        /// </summary>
        UniTask RegisterSheetAsync(Route route, CancellationToken cancellationToken = default);

        /// <summary>
        /// シートを表示する。今表示されているシートは非アクティブ化して隠し、
        /// 対象を表示してアクティブ化する。既に表示されているシートには何もしない
        /// </summary>
        UniTask ShowSheetAsync(Route route, CancellationToken cancellationToken = default);

        /// <summary>今表示されているシートを非アクティブ化して隠す</summary>
        UniTask HideSheetAsync(CancellationToken cancellationToken = default);

        /// <summary>シートの登録を外し、インスタンスを解放する。表示中なら先に隠す</summary>
        UniTask UnregisterSheetAsync(Route route, CancellationToken cancellationToken = default);

        /// <summary>
        /// 履歴を上から順に全て閉じて、インスタンスを解放する。
        /// 呼び出し待ちの Invoke はキャンセルになる。終了後は遷移を受け付けない
        /// </summary>
        UniTask ShutdownAsync(CancellationToken cancellationToken = default);
    }
}
