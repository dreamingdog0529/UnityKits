using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation.Tests.EditMode
{
    // パラメータは本番ローダーと同じく、インストーラーから組み立てたコンテナ経由で届ける
    internal sealed class FakeSceneLoader : ILoadedSceneLoader
    {
        private const float MidLoadProgress = 0.5f;

        private readonly Dictionary<SceneSource, SceneHandler?> _entrypoints = new();
        private readonly Dictionary<SceneSource, IScreenNavigator?> _screenNavigators = new();
        private readonly Dictionary<SceneSource, List<IUniTaskAsyncDisposable>> _asyncCleanups = new();
        private readonly HashSet<SceneSource> _failOnLoad = new();
        private readonly HashSet<SceneSource> _failOnUnload = new();
        private readonly HashSet<SceneSource> _throwEntrypointOnNextLoad = new();
        private readonly HashSet<SceneSource> _deferredLoads = new();
        private readonly Dictionary<SceneSource, (UniTaskCompletionSource<ILoadedScene> Source, IInstaller ParamInstaller)> _pendingLoads = new();
        private readonly Dictionary<SceneSource, int> _loadCounts = new();
        private readonly List<FakeLoadedScene> _loaded = new();

        public IReadOnlyList<FakeLoadedScene> Loaded => _loaded;

        public IReadOnlyDictionary<SceneSource, int> LoadCounts => _loadCounts;

        public FakeSceneLoader Register(SceneSource scene, SceneHandler? entrypoint = null)
        {
            _entrypoints[scene] = entrypoint;
            return this;
        }

        public FakeSceneLoader RegisterScreenNavigator(SceneSource scene, IScreenNavigator? screenNavigator)
        {
            _screenNavigators[scene] = screenNavigator;
            return this;
        }

        public FakeSceneLoader RegisterAsyncCleanup(SceneSource scene, IUniTaskAsyncDisposable cleanup)
        {
            if (!_asyncCleanups.TryGetValue(scene, out var list))
            {
                list = new List<IUniTaskAsyncDisposable>();
                _asyncCleanups[scene] = list;
            }

            list.Add(cleanup);
            return this;
        }

        public FakeSceneLoader FailOnLoad(SceneSource scene)
        {
            _failOnLoad.Add(scene);
            return this;
        }

        public FakeSceneLoader FailOnUnload(SceneSource scene)
        {
            _failOnUnload.Add(scene);
            return this;
        }

        public void ClearUnloadFailure(SceneSource scene) => _failOnUnload.Remove(scene);

        public FakeSceneLoader ThrowEntrypointOnNextLoad(SceneSource scene)
        {
            _throwEntrypointOnNextLoad.Add(scene);
            return this;
        }

        internal bool IsUnloadFailing(SceneSource scene) => _failOnUnload.Contains(scene);

        public FakeSceneLoader DeferLoad(SceneSource scene)
        {
            _deferredLoads.Add(scene);
            return this;
        }

        public void CompleteDeferredLoad(SceneSource scene)
        {
            if (!_pendingLoads.TryGetValue(scene, out var pending))
                throw new InvalidOperationException($"No deferred load is pending for {scene}.");

            _pendingLoads.Remove(scene);
            pending.Source.TrySetResult(CreateHandle(scene, pending.ParamInstaller));
        }

        public FakeLoadedScene? FindLoaded(SceneSource scene)
        {
            foreach (var handle in _loaded)
            {
                if (Equals(handle.Reference, scene))
                    return handle;
            }

            return null;
        }

        public UniTask<ILoadedScene> LoadAsync(SceneSource scene, IInstaller paramInstaller, IProgress<float> progress)
        {
            if (_failOnLoad.Contains(scene))
            {
                return UniTask.FromException<ILoadedScene>(new SceneLoadException($"Load failed (injected): {scene}"));
            }

            progress?.Report(MidLoadProgress);

            if (_deferredLoads.Contains(scene))
            {
                var source = new UniTaskCompletionSource<ILoadedScene>();
                _pendingLoads[scene] = (source, paramInstaller);
                return source.Task;
            }

            return UniTask.FromResult<ILoadedScene>(CreateHandle(scene, paramInstaller));
        }

        private FakeLoadedScene CreateHandle(SceneSource scene, IInstaller paramInstaller)
        {
            _loadCounts[scene] = _loadCounts.TryGetValue(scene, out var count) ? count + 1 : 1;
            var throwEntrypoint = _throwEntrypointOnNextLoad.Remove(scene);
            var builder = new ContainerBuilder();
            paramInstaller?.Install(builder);
            var cleanups = _asyncCleanups.TryGetValue(scene, out var registeredCleanups) ? registeredCleanups.ToArray() : Array.Empty<IUniTaskAsyncDisposable>();
            var handle = new FakeLoadedScene(this, scene, _entrypoints.TryGetValue(scene, out var entrypoint) ? entrypoint : null, throwEntrypoint ? new InvalidOperationException($"Entrypoint resolution failed (injected): {scene}") : null)
            {
                ScreenNavigator = _screenNavigators.TryGetValue(scene, out var screenNavigator) ? screenNavigator : null,
                AsyncCleanups = cleanups,
                Container = builder.Build(),
            };
            _loaded.Add(handle);
            return handle;
        }

        internal void NotifyUnloaded(FakeLoadedScene handle) => _loaded.Remove(handle);
    }

    internal sealed class FakeLoadedScene : ILoadedScene
    {
        private readonly FakeSceneLoader _owner;
        private readonly SceneHandler? _entrypoint;
        private readonly Exception? _entrypointException;
        private bool _entrypointExceptionThrown;

        internal FakeLoadedScene(FakeSceneLoader owner, SceneSource reference, SceneHandler? entrypoint, Exception? entrypointException = null)
        {
            _owner = owner;
            Reference = reference;
            _entrypoint = entrypoint;
            _entrypointException = entrypointException;
        }

        public SceneSource Reference { get; }

        public IScreenNavigator? ScreenNavigator { get; internal set; }

        public IReadOnlyList<IUniTaskAsyncDisposable> AsyncCleanups { get; internal set; } = Array.Empty<IUniTaskAsyncDisposable>();

        public IObjectResolver Container { get; internal set; } = null!;

        public SceneHandler? Handler
        {
            get
            {
                if (_entrypointException is not null && !_entrypointExceptionThrown)
                {
                    _entrypointExceptionThrown = true;
                    throw _entrypointException;
                }

                return _entrypoint;
            }
        }

        public int ActivationCount { get; private set; }

        public bool Unloaded { get; private set; }

        public void Activate() => ActivationCount++;

        public UniTask UnloadAsync()
        {
            if (_owner.IsUnloadFailing(Reference))
            {
                return UniTask.FromException(new SceneLoadException($"Unload failed (injected): {Reference}"));
            }

            Unloaded = true;
            _owner.NotifyUnloaded(this);
            return UniTask.CompletedTask;
        }
    }
}
