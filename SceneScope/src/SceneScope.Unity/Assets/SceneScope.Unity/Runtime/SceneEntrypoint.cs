using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope
{
    public enum BackInputResult
    {
        /// <summary>既定の動きにします。そのシーンのレイヤーを1つ戻ります。</summary>
        GoBack,

        /// <summary>シーンが入力を使いました。遷移は起きません。</summary>
        Consumed,
    }

    /// <summary>パラメータを受け取らないシーンのための、印代わりのパラメータ型です。</summary>
    public readonly struct EmptySceneParam { }

    /// <summary>状態を覚えないシーンのための、印代わりの状態型です。</summary>
    public readonly struct EmptySceneState { }

    /// <summary>
    /// シーンの入り口です。VContainer 自体のエントリポイントとは違って、
    /// <see cref="SceneEntrypoint"/> は <see cref="ISceneNavigator"/> に直接動かしてもらいます。
    /// 自分のシーンがレイヤーの一番上になったときに入り、シーンがアンロードされる直前に出て、
    /// Push で「Push 時にアンロードするレイヤー」に置いていかれるときには状態を覚えるよう
    /// 頼まれます。
    ///
    /// 使い方は、<see cref="SceneEntrypoint{TParam, TState}"/> を継承したクラスを作って、
    /// シーンの LifetimeScope に <see cref="SceneEntrypoint"/> として登録してください。例えば
    /// <c>builder.Register&lt;MyEntrypoint&gt;(Lifetime.Singleton).As&lt;SceneEntrypoint&gt;()</c>
    /// のようにします。<see cref="SceneEntrypoint"/> が登録されていないシーンは今までどおりで、
    /// 出入りの呼び出しは行われません。
    /// </summary>
    public abstract class SceneEntrypoint
    {
        /// <summary>遷移でシーンがアンロードされる直前に呼ばれます。</summary>
        public virtual UniTask ExitAsync(
            SceneExitContext context,
            CancellationToken cancellationToken
        ) => UniTask.CompletedTask;

        /// <summary>
        /// 戻る入力（ESC など）へのシーンの答えで、
        /// <see cref="ISceneNavigator.HandleBackInputAsync"/> から聞かれます。既定では
        /// <see cref="BackInputResult.GoBack"/> を返して、Navigator に1つ戻ってもらいます。
        /// シーン側の処理（ポーズダイアログを開くなど）をしたい場合は上書きして、処理できたら
        /// <see cref="BackInputResult.Consumed"/> を返してください。
        /// </summary>
        public virtual UniTask<BackInputResult> HandleBackInputAsync(
            CancellationToken cancellationToken
        ) => UniTask.FromResult(BackInputResult.GoBack);

        internal abstract UniTask InvokeEnterAsync(
            SceneEnterContext context,
            CancellationToken cancellationToken
        );

        internal abstract object InvokeCaptureState();

        internal abstract SceneEnterContext CreateEnterContext(
            SceneReference scene,
            SceneTransitionMode mode,
            SceneReference from,
            object param,
            object restoredState
        );
    }

    /// <summary>
    /// 型付きの <see cref="SceneEntrypoint"/> です。<typeparamref name="TParam"/> はその
    /// シーンが Push されるときのパラメータの型、<typeparamref name="TState"/> はシーンを
    /// 離れるときに覚えておいて、戻ってきたときに渡し直す状態の型です。
    /// </summary>
    public abstract class SceneEntrypoint<TParam, TState> : SceneEntrypoint
        where TState : struct
    {
        /// <summary>
        /// シーンのロードが終わって、レイヤーの一番上になったあとに呼ばれます。シーンが
        /// アンロードされたあとに Pop で戻ってきたときは、
        /// <see cref="SceneEnterContext{TParam, TState}.RestoredState"/> から組み直してください。
        /// </summary>
        public abstract UniTask EnterAsync(
            SceneEnterContext<TParam, TState> context,
            CancellationToken cancellationToken
        );

        /// <summary>
        /// 「Push 時にアンロードするレイヤー」（<see cref="SceneLayer.Screen"/> など）で、
        /// Push によってこのシーンが置いていかれるときに呼ばれます。
        /// <see cref="SceneEntrypoint.ExitAsync"/> の直前です。Pop でこのシーンに戻ってきた
        /// ときに組み直すための状態を返してください。
        /// </summary>
        public abstract TState CaptureState();

        internal sealed override UniTask InvokeEnterAsync(
            SceneEnterContext context,
            CancellationToken cancellationToken
        )
        {
            if (context is not SceneEnterContext<TParam, TState> typed)
            {
                throw new InvalidOperationException(
                    $"Enter context type mismatch for {context.Scene}: expected {typeof(SceneEnterContext<TParam, TState>)}, actual {context.GetType()}"
                );
            }

            return EnterAsync(typed, cancellationToken);
        }

        internal sealed override object InvokeCaptureState() => CaptureState();

        internal sealed override SceneEnterContext CreateEnterContext(
            SceneReference scene,
            SceneTransitionMode mode,
            SceneReference from,
            object param,
            object restoredState
        )
        {
            if (param is not null && param is not TParam)
            {
                throw new InvalidOperationException(
                    $"Parameter type mismatch for {scene}: expected {typeof(TParam)}, actual {param.GetType()}. "
                        + "Push the scene with a parameter of the type its entrypoint declares."
                );
            }

            if (restoredState is not null && restoredState is not TState)
            {
                throw new InvalidOperationException(
                    $"Restored state type mismatch for {scene}: expected {typeof(TState)}, actual {restoredState.GetType()}"
                );
            }

            return new SceneEnterContext<TParam, TState>(
                scene,
                mode,
                from,
                param is null ? default : (TParam)param,
                restoredState is null ? (TState?)null : (TState)restoredState
            );
        }
    }
}
