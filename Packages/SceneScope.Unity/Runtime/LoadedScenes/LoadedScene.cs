using System;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace UnityKits.SceneScope
{
    internal sealed class LoadedScene : ILoadedScene
    {
        readonly Func<UniTask> _unload;
        SceneEntrypoint _entrypoint;
        bool _entrypointResolved;
        UnityKits.SceneScope.Navigation.IScreenNavigator _screenNavigator;
        bool _screenNavigatorResolved;

        public LoadedScene(Scene scene, Func<UniTask> unload)
        {
            Scene = scene;
            _unload = unload ?? throw new ArgumentNullException(nameof(unload));
        }

        public static LoadedScene Adopt(Scene scene) => new(scene, () => UnloadAdoptedAsync(scene));

        public Scene Scene { get; }

        public SceneEntrypoint Entrypoint
        {
            get
            {
                if (!_entrypointResolved)
                {
                    var scope = FindScope();
                    _entrypoint = scope != null ? scope.Entrypoint : null;
                    _entrypointResolved = true;
                }
                return _entrypoint;
            }
        }

        public UnityKits.SceneScope.Navigation.IScreenNavigator ScreenNavigator
        {
            get
            {
                if (!_screenNavigatorResolved)
                {
                    var scope = FindScope();
                    _screenNavigator = scope != null ? scope.ScreenNavigator : null;
                    _screenNavigatorResolved = true;
                }
                return _screenNavigator;
            }
        }

        public void Activate() => SceneManager.SetActiveScene(Scene);

        public UniTask UnloadAsync() => _unload();

        SceneLifetimeScope FindScope()
        {
            if (!Scene.IsValid() || !Scene.isLoaded)
                return null;

            foreach (var root in Scene.GetRootGameObjects())
            {
                var scope = root.GetComponentInChildren<SceneLifetimeScope>(true);
                if (scope != null && scope.Container != null)
                    return scope;
            }

            return null;
        }

        static async UniTask UnloadAdoptedAsync(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
                return;

            // ロードされている最後の1つはアンロードできないため、先に空の受け皿シーンを作る
            if (SceneManager.loadedSceneCount == 1)
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("Empty"));
            }

            var operation = SceneManager.UnloadSceneAsync(scene);
            if (operation != null)
            {
                await operation.ToUniTask();
            }
        }
    }
}
