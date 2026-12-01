using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using VContainer.Unity;

namespace SceneScope.Tests.EditMode
{
    /// <summary>
    /// EditMode テスト用の <see cref="ISceneLoader"/> の偽物です。本物のシーンをロードする
    /// 代わりに、<see cref="SceneReference"/> ごとに用意した <see cref="FakeLoadedScene"/> の
    /// ハンドルを渡すので、シーンアセットなしで Navigator のスタックや出入りの
    /// 動きを確認できます。シーンごとのエントリポイント、ロード回数の数え方、失敗の
    /// 仕込み方を用意してあります。
    ///
    /// パラメータインストーラーは無視します。パラメータをロードされたシーンのコンテナへ
    /// 届けるのは本番ローダーの仕事で、Navigator はパラメータを（入場コンテキスト経由で）
    /// エントリポイントへ直接渡します。このテストで確認するのはそちらのほうです。
    /// </summary>
    internal sealed class FakeSceneLoader : ISceneLoader
    {
        readonly Dictionary<SceneReference, SceneEntrypoint> _entrypoints = new();
        readonly Dictionary<SceneReference, SceneScope.Navigation.IScreenNavigator> _screenNavigators = new();
        readonly HashSet<SceneReference> _failOnLoad = new();
        readonly HashSet<SceneReference> _failOnUnload = new();
        readonly HashSet<SceneReference> _throwEntrypointOnNextLoad = new();
        readonly HashSet<SceneReference> _deferredLoads = new();
        readonly Dictionary<SceneReference, UniTaskCompletionSource<ILoadedScene>> _pendingLoads = new();
        readonly Dictionary<SceneReference, int> _loadCounts = new();
        readonly List<FakeLoadedScene> _loaded = new();

        public IReadOnlyList<FakeLoadedScene> Loaded => _loaded;

        public IReadOnlyDictionary<SceneReference, int> LoadCounts => _loadCounts;

        public FakeSceneLoader Register(SceneReference scene, SceneEntrypoint entrypoint = null)
        {
            _entrypoints[scene] = entrypoint;
            return this;
        }

        public FakeSceneLoader RegisterScreenNavigator(SceneReference scene, SceneScope.Navigation.IScreenNavigator screenNavigator)
        {
            _screenNavigators[scene] = screenNavigator;
            return this;
        }

        public FakeSceneLoader FailOnLoad(SceneReference scene)
        {
            _failOnLoad.Add(scene);
            return this;
        }

        public FakeSceneLoader FailOnUnload(SceneReference scene)
        {
            _failOnUnload.Add(scene);
            return this;
        }

        public void ClearUnloadFailure(SceneReference scene) => _failOnUnload.Remove(scene);

        public FakeSceneLoader ThrowEntrypointOnNextLoad(SceneReference scene)
        {
            _throwEntrypointOnNextLoad.Add(scene);
            return this;
        }

        internal bool IsUnloadFailing(SceneReference scene) => _failOnUnload.Contains(scene);

        public FakeSceneLoader DeferLoad(SceneReference scene)
        {
            _deferredLoads.Add(scene);
            return this;
        }

        public void CompleteDeferredLoad(SceneReference scene)
        {
            if (!_pendingLoads.TryGetValue(scene, out var source))
                throw new InvalidOperationException($"No deferred load is pending for {scene}.");
            _pendingLoads.Remove(scene);
            source.TrySetResult(CreateHandle(scene));
        }

        public FakeLoadedScene FindLoaded(SceneReference scene)
        {
            foreach (var handle in _loaded)
            {
                if (handle.Reference == scene)
                    return handle;
            }
            return null;
        }

        public UniTask<ILoadedScene> LoadAsync(SceneReference scene, IInstaller paramInstaller, IProgress<float> progress)
        {
            if (_failOnLoad.Contains(scene))
            {
                return UniTask.FromException<ILoadedScene>(new SceneLoadException($"Load failed (injected): {scene}"));
            }

            // ロードの途中の、決まった値です。（遅らせた）ロードの最中に、Navigator の
            // 遷移の進み具合をテストで確認できるようにするためです。
            progress?.Report(0.5f);

            if (_deferredLoads.Contains(scene))
            {
                var source = new UniTaskCompletionSource<ILoadedScene>();
                _pendingLoads[scene] = source;
                return source.Task;
            }

            return UniTask.FromResult<ILoadedScene>(CreateHandle(scene));
        }

        FakeLoadedScene CreateHandle(SceneReference scene)
        {
            _loadCounts[scene] = _loadCounts.TryGetValue(scene, out var count) ? count + 1 : 1;
            var throwEntrypoint = _throwEntrypointOnNextLoad.Remove(scene);
            var handle = new FakeLoadedScene(this, scene, _entrypoints.TryGetValue(scene, out var entrypoint) ? entrypoint : null, throwEntrypoint ? new InvalidOperationException($"Entrypoint resolution failed (injected): {scene}") : null) { ScreenNavigator = _screenNavigators.TryGetValue(scene, out var screenNavigator) ? screenNavigator : null };
            _loaded.Add(handle);
            return handle;
        }

        internal void NotifyUnloaded(FakeLoadedScene handle) => _loaded.Remove(handle);
    }

    /// <summary>
    /// <see cref="ILoadedScene"/> の偽物です。Unity のシーンの仕組みには触らず、
    /// アクティブ化とアンロードを記録します。
    /// </summary>
    internal sealed class FakeLoadedScene : ILoadedScene
    {
        readonly FakeSceneLoader _owner;
        readonly SceneEntrypoint _entrypoint;
        readonly Exception _entrypointException;
        bool _entrypointExceptionThrown;

        internal FakeLoadedScene(FakeSceneLoader owner, SceneReference reference, SceneEntrypoint entrypoint, Exception entrypointException = null)
        {
            _owner = owner;
            Reference = reference;
            _entrypoint = entrypoint;
            _entrypointException = entrypointException;
        }

        public SceneReference Reference { get; }

        public SceneScope.Navigation.IScreenNavigator ScreenNavigator { get; internal set; }

        public SceneEntrypoint Entrypoint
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
