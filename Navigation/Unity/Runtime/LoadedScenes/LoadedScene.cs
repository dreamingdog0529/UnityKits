using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace UnityKits.Navigation
{
    internal sealed class LoadedScene : ILoadedScene
    {
        private readonly SceneLoadHandle _handle;
        private SceneEntrypoint? _entrypoint;
        private bool _entrypointResolved;
        private IScreenNavigator? _screenNavigator;
        private bool _screenNavigatorResolved;
        private IReadOnlyList<IUniTaskAsyncDisposable>? _asyncCleanups;
        private bool _asyncCleanupsResolved;

        public LoadedScene(SceneLoadHandle handle)
        {
            _handle = handle;
        }

        public Scene Scene => _handle.Scene;

        public SceneEntrypoint? Entrypoint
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
}
