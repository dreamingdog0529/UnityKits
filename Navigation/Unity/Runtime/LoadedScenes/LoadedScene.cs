using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;
using VContainer.Unity;

namespace UnityKits.Navigation
{
    internal sealed class LoadedScene : ILoadedScene
    {
        private readonly SceneHandle _handle;
        private SceneHandler? _handler;
        private bool _handlerResolved;
        private IScreenNavigator? _screenNavigator;
        private bool _screenNavigatorResolved;
        private IReadOnlyList<IUniTaskAsyncDisposable>? _asyncCleanups;
        private bool _asyncCleanupsResolved;

        public LoadedScene(SceneHandle handle)
        {
            _handle = handle ?? throw new ArgumentNullException(nameof(handle));
        }

        public Scene Scene => _handle.Scene;

        public SceneHandler? Handler
        {
            get
            {
                if (!_handlerResolved)
                {
                    var scope = FindScope();
                    _handler = scope != null ? scope.Handler : null;
                    _handlerResolved = true;
                }

                return _handler;
            }
        }

        public IScreenNavigator? ScreenNavigator
        {
            get
            {
                if (!_screenNavigatorResolved)
                {
                    var scope = FindScope();
                    _screenNavigator = scope != null ? scope.AttachedScreenNavigator : null;
                    _screenNavigatorResolved = true;
                }

                return _screenNavigator;
            }
        }

        public IReadOnlyList<IUniTaskAsyncDisposable> AsyncCleanups
        {
            get
            {
                if (!_asyncCleanupsResolved)
                {
                    var scope = FindScope();
                    _asyncCleanups = scope != null ? scope.AsyncCleanups : Array.Empty<IUniTaskAsyncDisposable>();
                    _asyncCleanupsResolved = true;
                }

                return _asyncCleanups!;
            }
        }

        public void Activate() => SceneManager.SetActiveScene(Scene);

        public UniTask UnloadAsync() => _handle.UnloadAsync();

        private SceneLifetimeScope? FindScope()
        {
            if (!Scene.IsValid() || !Scene.isLoaded)
                return null;

            foreach (var root in Scene.GetRootGameObjects())
            {
                var scope = root.GetComponentInChildren<SceneLifetimeScope>(true);
                if (scope != null && scope.Container is not null)
                    return scope;
            }

            return null;
        }
    }

    internal sealed class ScopedLoadedSceneLoader : ILoadedSceneLoader
    {
        private readonly LifetimeScope _rootScope;
        private readonly ISceneLoader _loader;

        public ScopedLoadedSceneLoader(LifetimeScope rootScope, ISceneLoader loader)
        {
            _rootScope = rootScope != null ? rootScope : throw new ArgumentNullException(nameof(rootScope));
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
        }

        public async UniTask<ILoadedScene> LoadAsync(SceneSource scene, IInstaller paramInstaller, IProgress<float> progress)
        {
            var options = new SceneLoadOptions { ParentScope = _rootScope, Installer = paramInstaller };
            var handle = await _loader.LoadAsync(scene, options, progress, CancellationToken.None);
            return new LoadedScene(handle);
        }
    }
}
