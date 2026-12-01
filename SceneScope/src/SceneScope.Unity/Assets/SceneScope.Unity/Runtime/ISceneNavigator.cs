using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope
{
    /// <summary>
    /// シーンをレイヤーごとのスタックで管理するナビゲーターです。最初からあるレイヤーは2つで、
    /// <see cref="SceneLayer.Screen"/>（排他・全面表示。一番上のシーン1つだけをロードしておく
    /// 作り直し方式）と <see cref="SceneLayer.Overlay"/>（重ね表示。複数のシーンを同時に
    /// アクティブにできます）です。レイヤーを指定しない呼び出しは
    /// <see cref="SceneLayer.Screen"/> への呼び出しとして扱います。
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

        /// <summary>
        /// <see cref="SceneLayer.Screen"/> レイヤーで今ロードされている（一番上の）シーンの情報です。
        /// <see cref="SceneLayer.Screen"/> レイヤーにエントリがない場合は null です。
        /// </summary>
        SceneReference Current { get; }

        /// <summary>遷移（Push / Replace / ResetTo / Pop。戻る入力でレイヤーを閉じる場合も含みます）の途中かどうかです。</summary>
        bool IsTransitioning { get; }

        /// <summary>
        /// 進行中の遷移が対象にしているレイヤーです。遷移の途中でないとき
        /// （<see cref="IsTransitioning"/> が false のとき）は null です。
        /// </summary>
        SceneLayer? TransitioningLayer { get; }

        /// <summary>
        /// 進行中の遷移の進み具合（0 から 1）です。入ってくるシーンのロードを追っていて
        /// （進捗を測れるのはこの段階だけです）、ロードが終わると 1 になって、遷移が終わるまで
        /// そのまま保たれます。遷移が始まるときに 0 に戻り、失敗したりキャンセルされたときも 0 に戻ります。
        /// </summary>
        float TransitionProgress { get; }

        /// <summary><see cref="IsTransitioning"/> の変化を流すストリームで、今の値も一緒に持っています。</summary>
        IReadOnlyAsyncReactiveProperty<bool> IsTransitioningState { get; }

        IReadOnlyAsyncReactiveProperty<float> TransitionProgressState { get; }

        /// <summary>
        /// このナビゲーターに登録されているレイヤーを、登録した順に並べたものです
        /// （最初が <see cref="SceneLayer.Screen"/>、次が <see cref="SceneLayer.Overlay"/>、
        /// それから独自レイヤーが登録順）。この並びの中で最後にシーンを持っているレイヤーが、
        /// 一番手前のレイヤーです。
        /// </summary>
        IReadOnlyCollection<SceneLayer> RegisteredLayers { get; }

        INavigatorLayerView Layer(SceneLayer layer);

        void RegisterLayer(SceneLayer layer, LayerPolicy policy);

        UniTask PushAsync(SceneReference scene, CancellationToken cancellationToken = default);

        UniTask PushAsync<TParam>(
            SceneReference scene,
            TParam param,
            CancellationToken cancellationToken = default
        );

        UniTask PushAsync(
            SceneLayer layer,
            SceneReference scene,
            CancellationToken cancellationToken = default
        );

        UniTask PushAsync<TParam>(
            SceneLayer layer,
            SceneReference scene,
            TParam param,
            CancellationToken cancellationToken = default
        );

        UniTask ReplaceAsync(SceneReference scene, CancellationToken cancellationToken = default);

        UniTask ReplaceAsync<TParam>(
            SceneReference scene,
            TParam param,
            CancellationToken cancellationToken = default
        );

        UniTask ReplaceAsync(
            SceneLayer layer,
            SceneReference scene,
            CancellationToken cancellationToken = default
        );

        UniTask ReplaceAsync<TParam>(
            SceneLayer layer,
            SceneReference scene,
            TParam param,
            CancellationToken cancellationToken = default
        );

        UniTask PopAsync(CancellationToken cancellationToken = default);

        UniTask PopAsync(SceneLayer layer, CancellationToken cancellationToken = default);

        UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default);

        UniTask<bool> TryPopAsync(SceneLayer layer, CancellationToken cancellationToken = default);

        UniTask<bool> TryBackAsync(SceneLayer layer, CancellationToken cancellationToken = default);

        UniTask ResetToAsync(SceneReference scene, CancellationToken cancellationToken = default);

        UniTask ResetToAsync<TParam>(
            SceneReference scene,
            TParam param,
            CancellationToken cancellationToken = default
        );

        UniTask ResetToAsync(
            SceneLayer layer,
            SceneReference scene,
            CancellationToken cancellationToken = default
        );

        UniTask ResetToAsync<TParam>(
            SceneLayer layer,
            SceneReference scene,
            TParam param,
            CancellationToken cancellationToken = default
        );

        UniTask ClearHistoryAsync(CancellationToken cancellationToken = default);

        UniTask ClearHistoryAsync(SceneLayer layer, CancellationToken cancellationToken = default);

        UniTask<bool> HandleBackInputAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Navigator を通さずにロードされたアクティブなシーン（エディタで開いてそのまま再生した
        /// シーンなど）を、<see cref="SceneLayer.Screen"/> レイヤーの唯一のエントリとして取り込みます。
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
        /// どれかのレイヤーにすでにエントリがある場合は例外になります。取り込みができるのは
        /// 最初の遷移より前だけです。アクティブなシーンに取り込めるスコープがない場合は
        /// false を返します。
        /// </summary>
        UniTask<bool> TryEnterLoadedSceneAsync(CancellationToken cancellationToken = default);
    }
}
