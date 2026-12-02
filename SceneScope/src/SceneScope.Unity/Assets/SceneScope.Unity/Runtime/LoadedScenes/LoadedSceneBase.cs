using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace SceneScope
{
    internal abstract class LoadedSceneBase : ILoadedScene
    {
        SceneEntrypoint _entrypoint;
        bool _entrypointResolved;
        SceneScope.Navigation.IScreenNavigator _screenNavigator;
        bool _screenNavigatorResolved;

        protected LoadedSceneBase(Scene scene) => Scene = scene;

        public Scene Scene { get; }

        public SceneEntrypoint Entrypoint
        {
            get
            {
                if (!_entrypointResolved)
                {
                    _entrypoint = SceneContainerResolver.ResolveEntrypoint(Scene);
                    _entrypointResolved = true;
                }
                return _entrypoint;
            }
        }

        public SceneScope.Navigation.IScreenNavigator ScreenNavigator
        {
            get
            {
                if (!_screenNavigatorResolved)
                {
                    _screenNavigator = SceneContainerResolver.ResolveScreenNavigator(Scene);
                    _screenNavigatorResolved = true;
                }
                return _screenNavigator;
            }
        }

        public void Activate() => SceneManager.SetActiveScene(Scene);

        public abstract UniTask UnloadAsync();
    }
}
