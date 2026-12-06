namespace UnityKits.Navigation
{
    public sealed class SceneEnterContext
    {
        internal SceneEnterContext(SceneSource scene, NavigationMode mode, SceneSource? from, object? restoredState)
        {
            Scene = scene;
            Mode = mode;
            From = from;
            RestoredState = restoredState;
        }

        public SceneSource Scene { get; }

        public NavigationMode Mode { get; }

        public SceneSource? From { get; }

        public bool IsBackNavigation => Mode == NavigationMode.Back;

        internal object? RestoredState { get; }
    }

    public sealed class SceneExitContext
    {
        internal SceneExitContext(SceneSource scene, NavigationMode mode, SceneSource? to)
        {
            Scene = scene;
            Mode = mode;
            To = to;
        }

        public SceneSource Scene { get; }

        public NavigationMode Mode { get; }

        public SceneSource? To { get; }
    }
}
