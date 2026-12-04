namespace UnityKits.Navigation
{
    public enum SceneTransitionMode
    {
        Push = 0,

        Replace = 1,

        Reset = 2,

        Back = 3,
    }

    public sealed class SceneEnterContext
    {
        public SceneReference Scene { get; }

        public SceneTransitionMode Mode { get; }

        public SceneReference? From { get; }

        public bool IsBackTransition => Mode == SceneTransitionMode.Back;

        internal object? RestoredState { get; }

        internal SceneEnterContext(SceneReference scene, SceneTransitionMode mode, SceneReference? from, object? restoredState)
        {
            Scene = scene;
            Mode = mode;
            From = from;
            RestoredState = restoredState;
        }
    }

    public sealed class SceneExitContext
    {
        public SceneReference Scene { get; }

        public SceneTransitionMode Mode { get; }

        public SceneReference? To { get; }

        internal SceneExitContext(SceneReference scene, SceneTransitionMode mode, SceneReference? to)
        {
            Scene = scene;
            Mode = mode;
            To = to;
        }
    }
}
