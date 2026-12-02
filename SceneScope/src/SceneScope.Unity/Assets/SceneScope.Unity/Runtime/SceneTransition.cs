namespace SceneScope
{
    public enum SceneTransitionMode
    {
        Push = 0,

        Replace = 1,

        Reset = 2,

        Back = 3,
    }

    public abstract class SceneEnterContext
    {
        public SceneReference Scene { get; }

        public SceneTransitionMode Mode { get; }

        public SceneReference From { get; }

        public bool IsRestored => Mode is SceneTransitionMode.Back;

        private protected SceneEnterContext(SceneReference scene, SceneTransitionMode mode, SceneReference from)
        {
            Scene = scene;
            Mode = mode;
            From = from;
        }
    }

    public sealed class SceneEnterContext<TParam, TState> : SceneEnterContext
        where TState : struct
    {
        public TParam Param { get; }

        public TState? RestoredState { get; }

        internal SceneEnterContext(SceneReference scene, SceneTransitionMode mode, SceneReference from, TParam param, TState? restoredState)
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
