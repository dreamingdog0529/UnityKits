using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope
{
    /// <summary>
    /// シーンを1つのスタックで管理するナビゲーターです。Push では今のシーンの状態を覚えて
    /// アンロードし、戻るときに読み直して復元します。重ねて出すもの（ダイアログや
    /// オーバーレイ）はシーンではなく、Navigation の画面として扱います。
    /// </summary>
    /// <remarks>
    /// 遷移の確定と例外の関係は、操作ごとに次のとおりです。
    /// <list type="bullet">
    /// <item>入場コールバック（<see cref="SceneEntrypoint"/> の EnterAsync）が例外を投げると、
    /// 操作自体は例外で終わりますが、遷移は確定済みです。スタックは新しい状態になっていて、
    /// 出ていくシーンは既にアンロードされている場合もあります。同じ操作を再試行する前に、
    /// <see cref="Current"/> などで今の状態を確認してください。</item>
    /// <item>ライフサイクルコールバック（EnterAsync / ExitAsync など）の中から遷移を
    /// 始めることはできません。再入を検出して <see cref="System.InvalidOperationException"/>
    /// になります。遷移したければ、コールバックの外で、今の遷移が終わってから呼んでください。</item>
    /// </list>
    /// </remarks>
    public interface ISceneNavigator
    {
        int Depth { get; }

        bool CanGoBack { get; }

        /// <summary>今ロードされている（一番上の）シーンの情報です。エントリがない場合は null です。</summary>
        SceneReference Current { get; }

        /// <summary>遷移（Push / Replace / ResetTo / Pop）の途中かどうかです。</summary>
        bool IsTransitioning { get; }

        /// <summary>
        /// 進行中の遷移の進み具合（0 から 1）です。入ってくるシーンのロードを追っていて
        /// （進捗を測れるのはこの段階だけです）、ロードが終わると 1 になって、遷移が終わるまで
        /// そのまま保たれます。遷移が始まるときに 0 に戻り、失敗したりキャンセルされたときも 0 に戻ります。
        /// </summary>
        float TransitionProgress { get; }

        /// <summary><see cref="IsTransitioning"/> の変化を流すストリームで、今の値も一緒に持っています。</summary>
        IReadOnlyAsyncReactiveProperty<bool> IsTransitioningState { get; }

        IReadOnlyAsyncReactiveProperty<float> TransitionProgressState { get; }

        UniTask PushAsync(SceneReference scene, CancellationToken cancellationToken = default);

        UniTask PushAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default);

        UniTask ReplaceAsync(SceneReference scene, CancellationToken cancellationToken = default);

        UniTask ReplaceAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default);

        UniTask PopAsync(CancellationToken cancellationToken = default);

        UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default);

        UniTask<bool> TryBackAsync(CancellationToken cancellationToken = default);

        UniTask ResetToAsync(SceneReference scene, CancellationToken cancellationToken = default);

        UniTask ResetToAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default);

        UniTask ClearHistoryAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// アプリ全体で1つだけの、戻る入力の入口です。手前から順に処理を試します。
        /// 最初に今のシーンの画面スタック（Navigation）が処理すれば、シーンは動きません。
        /// 次に今のシーンの <see cref="SceneEntrypoint"/> が
        /// <see cref="BackInputResult.Consumed"/> を返せば、遷移は起きません。
        /// どちらも処理しなければ、シーンのスタックを1つ戻します。
        /// どれかが処理したら true、スタックにエントリがないか、戻り先がなければ false を返します。
        /// </summary>
        UniTask<bool> HandleBackInputAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Navigator を通さずにロードされたアクティブなシーン（エディタで開いてそのまま再生した
        /// シーンなど）を、スタックの唯一のエントリとして取り込みます。
        /// そのシーンの <see cref="SceneEntrypoint"/> には
        /// <see cref="SceneTransitionMode.Reset"/> のコンテキスト（遷移元のシーンなし、パラメータは
        /// 既定値、復元状態なし）で入るので、最初からそのシーンへ遷移してきた場合とまったく同じです。
        /// それ以降は、普通に Navigator でロードしたシーンと同じ扱いになります（Push すれば状態を
        /// 覚えてアンロードされ、ResetTo すれば離脱してアンロードされ、戻るときは下記の情報から
        /// 読み直されます）。
        ///
        /// 取り込むには、そのシーンに <see cref="SceneLifetimeScope"/> があって、そのコンテナが
        /// 作り終わっていることが必要です。このスコープがあることが、取り込みを希望する合図に
        /// なっています。取り込んだエントリの情報は、シーン自体から、シーンのパスの
        /// <see cref="BuiltinSceneReference"/> として作ります。そのため、Pop でこのシーンに
        /// 戻るときはパスでの読み直しになり、Build Settings への登録が要ります（取り込んだシーン
        /// 自体への出入りとアンロードは、登録がなくても動きます）。
        ///
        /// すでにエントリがある場合は例外になります。取り込みができるのは
        /// 最初の遷移より前だけです。アクティブなシーンに取り込めるスコープがない場合は
        /// false を返します。
        /// </summary>
        UniTask<bool> TryEnterLoadedSceneAsync(CancellationToken cancellationToken = default);
    }
}
