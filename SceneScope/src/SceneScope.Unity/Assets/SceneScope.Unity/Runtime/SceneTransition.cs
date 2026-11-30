namespace SceneScope
{
    public enum SceneTransitionMode
    {
        /// <summary>今のシーンをレイヤーの履歴に残して、新しいシーンを上に積みます。</summary>
        Push = 0,

        /// <summary>今のシーンを捨てて、新しいシーンに取り替えます。</summary>
        Replace = 1,

        /// <summary>レイヤーの履歴を捨てて、新しいシーンだけの状態にします。</summary>
        Reset = 2,

        /// <summary>レイヤーの履歴の前のシーンに戻ります。</summary>
        Back = 3,
    }

    /// <summary>
    /// シーンに入る遷移についての情報です。Navigator がシーンに入るとき、そのシーンの
    /// <see cref="SceneEntrypoint"/> へ渡されます。型付きの形は
    /// <see cref="SceneEnterContext{TParam, TState}"/> を見てください。
    /// </summary>
    public abstract class SceneEnterContext
    {
        public SceneReference Scene { get; }

        public SceneTransitionMode Mode { get; }

        /// <summary>遷移元になるシーンです。出ていくシーンがない場合は null です。</summary>
        public SceneReference From { get; }

        public bool IsRestored => Mode is SceneTransitionMode.Back;

        private protected SceneEnterContext(
            SceneReference scene,
            SceneTransitionMode mode,
            SceneReference from
        )
        {
            Scene = scene;
            Mode = mode;
            From = from;
        }
    }

    /// <summary>
    /// 型付きの <see cref="SceneEnterContext"/> です。そのシーンが Push されたときの
    /// パラメータと、Pop で戻ってきたときには、離れるときに覚えておいた状態を持っています。
    /// </summary>
    public sealed class SceneEnterContext<TParam, TState> : SceneEnterContext
        where TState : struct
    {
        /// <summary>
        /// このエントリを積んだ Push / Replace / ResetTo の呼び出しに渡されたパラメータです。
        /// パラメータなしで Push された場合は <c>default(TParam)</c> です。
        /// </summary>
        public TParam Param { get; }

        /// <summary>
        /// このシーンを離れるときに <see cref="SceneEntrypoint{TParam, TState}.CaptureState"/> で
        /// 覚えた状態です。値があるのは、「Push でシーンがアンロードされるレイヤー」
        /// （<see cref="SceneLayer.Screen"/> など）で Pop で戻ってきたときだけです。シーンが
        /// 下にロードされたままだった場合（重ねるレイヤー）は、そのまま入り直すので null です。
        /// </summary>
        public TState? RestoredState { get; }

        internal SceneEnterContext(
            SceneReference scene,
            SceneTransitionMode mode,
            SceneReference from,
            TParam param,
            TState? restoredState
        )
            : base(scene, mode, from)
        {
            Param = param;
            RestoredState = restoredState;
        }
    }

    public sealed class SceneExitContext
    {
        public SceneReference Scene { get; }

        public SceneTransitionMode Mode { get; }

        public SceneReference To { get; }

        internal SceneExitContext(SceneReference scene, SceneTransitionMode mode, SceneReference to)
        {
            Scene = scene;
            Mode = mode;
            To = to;
        }
    }
}
