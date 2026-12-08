using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace UnityKits.Navigation.Unity
{
    public sealed class UnitySceneHandle : ISceneHandle
    {
        private const int StateActive = 0;
        private const int StateUnloading = 1;
        private const int StateUnloaded = 2;

        private readonly object _unloadGate = new();
        private readonly Func<ValueTask> _unloadAsync;
        private readonly Func<Scene, IUnitySceneContent?>? _contentResolver;
        private IUnitySceneContent? _content;
        private bool _contentResolved;
        private int _state = StateActive;
        private Task? _inFlightUnload;

        public UnitySceneHandle(
            Scene scene,
            Func<ValueTask> unloadAsync,
            Func<Scene, IUnitySceneContent?>? contentResolver = null
        )
        {
            Scene = scene;
            _unloadAsync = unloadAsync ?? throw new ArgumentNullException(nameof(unloadAsync));
            _contentResolver = contentResolver;
        }

        public Scene Scene { get; }

        public string Name => Scene.name;

        public bool IsUnloaded => Volatile.Read(ref _state) == StateUnloaded;

        public SceneHandler? Handler => ResolveContent()?.Handler;

        public IScreenNavigator? ScreenNavigator => ResolveContent()?.ScreenNavigator;

        public IReadOnlyList<IAsyncDisposable> AsyncCleanups =>
            ResolveContent()?.AsyncCleanups ?? Array.Empty<IAsyncDisposable>();

        public void Activate() => SceneManager.SetActiveScene(Scene);

        public ValueTask UnloadAsync()
        {
            Task unloadTask;
            lock (_unloadGate)
            {
                if (_state == StateUnloaded)
                {
                    return default;
                }

                if (_state == StateUnloading && _inFlightUnload is not null)
                {
                    unloadTask = _inFlightUnload;
                }
                else
                {
                    Volatile.Write(ref _state, StateUnloading);
                    unloadTask = RunUnloadAsync();
                    _inFlightUnload = unloadTask;
                }
            }

            return new ValueTask(unloadTask);
        }

        public ValueTask DisposeAsync() => UnloadAsync();

        internal UnitySceneHandle WithContentResolver(Func<Scene, IUnitySceneContent?> contentResolver) =>
            new(Scene, _unloadAsync, contentResolver);

        private async Task RunUnloadAsync()
        {
            try
            {
                await _unloadAsync().ConfigureAwait(false);
                lock (_unloadGate)
                {
                    Volatile.Write(ref _state, StateUnloaded);
                    _inFlightUnload = null;
                }
            }
            catch
            {
                lock (_unloadGate)
                {
                    Volatile.Write(ref _state, StateActive);
                    _inFlightUnload = null;
                }

                throw;
            }
        }

        private IUnitySceneContent? ResolveContent()
        {
            if (_contentResolved)
                return _content;

            _content = _contentResolver is not null ? _contentResolver(Scene) : null;
            _contentResolved = true;
            return _content;
        }
    }
}
