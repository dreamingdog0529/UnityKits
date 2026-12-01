using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace SceneScope
{
    internal sealed class BuiltinLoadedScene : ILoadedScene
    {
        SceneEntrypoint _entrypoint;
        bool _entrypointResolved;
        SceneScope.Navigation.IScreenNavigator _screenNavigator;
        bool _screenNavigatorResolved;

        public Scene Scene { get; }

        public BuiltinLoadedScene(Scene scene)
        {
            Scene = scene;
        }

        public SceneEntrypoint Entrypoint
        {
            get
            {
                if (!_entrypointResolved)
                {
                    _entrypoint = SceneEntrypointResolver.Resolve(Scene);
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
                    _screenNavigator = SceneEntrypointResolver.ResolveScreenNavigator(Scene);
                    _screenNavigatorResolved = true;
                }
                return _screenNavigator;
            }
        }

        public void Activate() => SceneManager.SetActiveScene(Scene);

        public async UniTask UnloadAsync()
        {
            var operation = SceneManager.UnloadSceneAsync(Scene);
            if (operation == null)
            {
                throw new SceneLoadException($"Failed to begin unloading builtin scene '{Scene.name}'.");
            }
            await operation.ToUniTask();
        }
    }
}
