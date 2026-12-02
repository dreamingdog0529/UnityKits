using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;
using VContainer;
using VContainer.Unity;

namespace SceneScope
{
    // 全てのロードは単一のゲートを通す。VContainerの静的スタックの取り違えを防げる唯一の保証であり、壊さない
    public sealed class SceneNavigator : ISceneNavigator, IDisposable
    {
        readonly ISceneLoader _loader;
        readonly SemaphoreSlim _gate = new(1, 1);

        readonly AsyncLocal<bool> _operationInProgress = new();
        readonly AsyncReactiveProperty<bool> _isTransitioningState = new(false);
        readonly AsyncReactiveProperty<float> _transitionProgressState = new(0f);
        readonly TransitionProgressSink _progressSink;
        readonly List<SceneEntry> _stack = new();

        readonly List<SceneEntry> _preserved = new();

        bool _disposed;

        public SceneNavigator(LifetimeScope root)
            : this(new EnqueueScopeSceneLoader(root)) { }

        internal SceneNavigator(ISceneLoader loader)
        {
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _progressSink = new TransitionProgressSink(this);
        }

        public int Depth => _stack.Count;
        public bool CanGoBack => _stack.Count > 1;
        public SceneReference Current => _stack.Count > 0 ? _stack[^1].Scene : null;

        public bool IsTransitioning => _isTransitioningState.Value;
        public float TransitionProgress => _transitionProgressState.Value;
        public IReadOnlyAsyncReactiveProperty<bool> IsTransitioningState => _isTransitioningState;
        public IReadOnlyAsyncReactiveProperty<float> TransitionProgressState => _transitionProgressState;

        public UniTask PushAsync(SceneReference scene, CancellationToken cancellationToken = default) => PushCoreAsync(scene, null, null, cancellationToken);

        public UniTask PushAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default) => PushCoreAsync(scene, MakeParamInstaller(param), param, cancellationToken);

        public UniTask ReplaceAsync(SceneReference scene, CancellationToken cancellationToken = default) => ReplaceCoreAsync(scene, null, null, cancellationToken);

        public UniTask ReplaceAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default) => ReplaceCoreAsync(scene, MakeParamInstaller(param), param, cancellationToken);

        public UniTask ResetToAsync(SceneReference scene, CancellationToken cancellationToken = default) => ResetToCoreAsync(scene, null, null, cancellationToken);

        public UniTask ResetToAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default) => ResetToCoreAsync(scene, MakeParamInstaller(param), param, cancellationToken);

        public UniTask PopAsync(CancellationToken cancellationToken = default) => PopCoreAsync(throwIfCannotGoBack: true, cancellationToken);

        public UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default) => PopCoreAsync(throwIfCannotGoBack: false, cancellationToken);

        public async UniTask ClearHistoryAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            try
            {
                while (_stack.Count > 1)
                {
                    var entry = _stack[^2];
                    if (entry.LoadedHandle is { } handle)
                    {
                        await ExitEntryAsync(entry, SceneTransitionMode.Reset, _stack[^1].Scene, cancellationToken);
                        await handle.UnloadAsync();
                        entry.LoadedHandle = null;
                    }

                    _stack.RemoveAt(_stack.Count - 2);
                }

                await UnloadPreservedAsync();
            }
            finally
            {
                _gate.Release();
            }
        }

        static IInstaller MakeParamInstaller<TParam>(TParam param) => new ParamInstaller<TParam>(param);

        sealed class ParamInstaller<TParam> : IInstaller
        {
            readonly TParam _param;

            public ParamInstaller(TParam param) => _param = param;

            public void Install(IContainerBuilder builder) => builder.RegisterInstance(_param);
        }

        async UniTask PushCoreAsync(SceneReference scene, IInstaller paramInstaller, object param, CancellationToken cancellationToken)
        {
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            BeginTransition();
            var reused = TakePreserved(scene);
            SceneEntry newEntry;
            ILoadedScene loaded;
            if (reused is not null)
            {
                newEntry = reused;
                newEntry.ParamInstaller = paramInstaller;
                newEntry.Param = param;
                newEntry.CapturedState = null;
                loaded = reused.LoadedHandle;
            }
            else
            {
                // LifetimeScope.Enqueueにはnullを渡せないため、先にエントリを作り、直されたParamInstallerをロードへ渡す
                newEntry = new SceneEntry(scene, paramInstaller, param);
                loaded = await LoadForTransitionAsync(scene, newEntry.ParamInstaller, cancellationToken);
            }

            var committed = false;
            var succeeded = false;
            try
            {
                newEntry.LoadedHandle = loaded;
                var previousTop = _stack.Count > 0 ? _stack[^1] : null;
                var context = loaded.Entrypoint?.CreateEnterContext(scene, SceneTransitionMode.Push, previousTop?.Scene, newEntry.Param, null);

                if (previousTop is { LoadedHandle: { } previousHandle })
                {
                    previousTop.CapturedState = CaptureStateGuarded(previousHandle.Entrypoint);
                    await ExitEntryAsync(previousTop, SceneTransitionMode.Push, scene, cancellationToken);
                    await previousHandle.UnloadAsync();
                    previousTop.LoadedHandle = null;
                }

                _stack.Add(newEntry);
                committed = true;
                loaded.Activate();
                await InvokeEnterGuardedAsync(loaded.Entrypoint, context, cancellationToken);
                succeeded = true;
            }
            catch
            {
                if (!committed)
                {
                    if (reused is not null)
                    {
                        _preserved.Add(newEntry);
                    }
                    else
                    {
                        newEntry.LoadedHandle = null;
                        await UnloadQuietlyAsync(loaded);
                    }
                }
                throw;
            }
            finally
            {
                EndTransition(succeeded);
                _gate.Release();
            }
        }

        async UniTask ReplaceCoreAsync(SceneReference scene, IInstaller paramInstaller, object param, CancellationToken cancellationToken)
        {
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            if (_stack.Count == 0)
            {
                _gate.Release();
                throw new InvalidOperationException("Cannot replace: the stack is empty. Call ResetToAsync first.");
            }

            BeginTransition();

            var newEntry = new SceneEntry(scene, paramInstaller, param);
            var loaded = await LoadForTransitionAsync(scene, newEntry.ParamInstaller, cancellationToken);

            var committed = false;
            var succeeded = false;
            try
            {
                newEntry.LoadedHandle = loaded;
                var previousTop = _stack[^1];
                var context = loaded.Entrypoint?.CreateEnterContext(scene, SceneTransitionMode.Replace, previousTop.Scene, newEntry.Param, null);

                if (previousTop.LoadedHandle is { } previousHandle)
                {
                    await ExitEntryAsync(previousTop, SceneTransitionMode.Replace, scene, cancellationToken);
                    await previousHandle.UnloadAsync();
                    previousTop.LoadedHandle = null;
                }

                _stack[^1] = newEntry;
                committed = true;
                loaded.Activate();
                await InvokeEnterGuardedAsync(loaded.Entrypoint, context, cancellationToken);
                succeeded = true;
            }
            catch
            {
                if (!committed)
                {
                    newEntry.LoadedHandle = null;
                    await UnloadQuietlyAsync(loaded);
                }
                throw;
            }
            finally
            {
                EndTransition(succeeded);
                _gate.Release();
            }
        }

        async UniTask ResetToCoreAsync(SceneReference scene, IInstaller paramInstaller, object param, CancellationToken cancellationToken)
        {
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            BeginTransition();
            var newEntry = new SceneEntry(scene, paramInstaller, param);
            var loaded = await LoadForTransitionAsync(scene, newEntry.ParamInstaller, cancellationToken);

            var committed = false;
            var succeeded = false;
            try
            {
                newEntry.LoadedHandle = loaded;
                var previousTop = _stack.Count > 0 ? _stack[^1] : null;
                var context = loaded.Entrypoint?.CreateEnterContext(scene, SceneTransitionMode.Reset, previousTop?.Scene, newEntry.Param, null);

                while (_stack.Count > 0)
                {
                    var top = _stack[^1];
                    if (top.LoadedHandle is { } handle)
                    {
                        await ExitEntryAsync(top, SceneTransitionMode.Reset, scene, cancellationToken);
                        await handle.UnloadAsync();
                        top.LoadedHandle = null;
                    }
                    _stack.RemoveAt(_stack.Count - 1);
                }

                await UnloadPreservedAsync();

                _stack.Add(newEntry);
                committed = true;
                loaded.Activate();
                await InvokeEnterGuardedAsync(loaded.Entrypoint, context, cancellationToken);
                succeeded = true;
            }
            catch
            {
                if (!committed)
                {
                    newEntry.LoadedHandle = null;
                    await UnloadQuietlyAsync(loaded);
                }
                throw;
            }
            finally
            {
                EndTransition(succeeded);
                _gate.Release();
            }
        }

        async UniTask<bool> PopCoreAsync(bool throwIfCannotGoBack, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            return await PopWithGateHeldAsync(throwIfCannotGoBack, cancellationToken);
        }

        async UniTask<bool> PopWithGateHeldAsync(bool throwIfCannotGoBack, CancellationToken cancellationToken)
        {
            if (_stack.Count <= 1)
            {
                _gate.Release();
                if (throwIfCannotGoBack)
                {
                    throw new InvalidOperationException("Cannot go back: there is no previous scene.");
                }
                return false;
            }

            BeginTransition();

            var outgoing = _stack[^1];
            var target = _stack[^2];

            var loadedNow = false;
            if (target.LoadedHandle is null)
            {
                target.LoadedHandle = await LoadForTransitionAsync(target.Scene, target.ParamInstaller, cancellationToken);
                loadedNow = true;
            }

            var succeeded = false;
            try
            {
                var context = target.LoadedHandle.Entrypoint?.CreateEnterContext(target.Scene, SceneTransitionMode.Back, outgoing.Scene, target.Param, target.CapturedState);

                try
                {
                    await ExitEntryAsync(outgoing, SceneTransitionMode.Back, target.Scene, cancellationToken);
                }
                catch
                {
                    if (loadedNow && await TryUnloadAsync(target.LoadedHandle))
                    {
                        target.LoadedHandle = null;
                    }
                    throw;
                }

                _stack.RemoveAt(_stack.Count - 1);
                target.LoadedHandle.Activate();

                if (outgoing.LoadedHandle is { } outgoingHandle)
                {
                    try
                    {
                        await outgoingHandle.UnloadAsync();
                    }
                    catch
                    {
                        _preserved.Add(outgoing);
                        throw;
                    }
                    outgoing.LoadedHandle = null;
                }

                target.CapturedState = null;
                await InvokeEnterGuardedAsync(target.LoadedHandle.Entrypoint, context, cancellationToken);

                succeeded = true;
                return true;
            }
            finally
            {
                EndTransition(succeeded);
                _gate.Release();
            }
        }

        public async UniTask<bool> HandleBackInputAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            if (_stack.Count == 0)
                return false;
            var top = _stack[^1];

            if (top.LoadedHandle?.ScreenNavigator is { } screenNavigator && await screenNavigator.TryHandleBackInputAsync(cancellationToken))
            {
                return true;
            }

            if (top.LoadedHandle?.Entrypoint is { } entrypoint)
            {
                var result = await entrypoint.HandleBackInputAsync(cancellationToken);
                if (result == BackInputResult.Consumed)
                    return true;
            }

            return await BackFallbackAsync(top, cancellationToken);
        }

        async UniTask<bool> BackFallbackAsync(SceneEntry expectedTop, CancellationToken cancellationToken)
        {
            await AcquireGateAsync(cancellationToken);

            if (_stack.Count == 0 || _stack[^1] != expectedTop)
            {
                _gate.Release();
                return !_stack.Contains(expectedTop);
            }

            if (_stack.Count > 1)
            {
                return await PopWithGateHeldAsync(throwIfCannotGoBack: true, cancellationToken);
            }

            _gate.Release();
            return false;
        }

        public async UniTask<bool> TryEnterLoadedSceneAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();
            ThrowIfAnySceneEntered();

            await AcquireGateAsync(cancellationToken);
            try
            {
                ThrowIfAnySceneEntered();

                var scene = SceneManager.GetActiveScene();
                if (FindAdoptableScope(scene) == null)
                    return false;

                cancellationToken.ThrowIfCancellationRequested();

                BeginTransition();
                var succeeded = false;
                try
                {
                    var reference = new BuiltinSceneReference(string.IsNullOrEmpty(scene.path) ? scene.name : scene.path);
                    var handle = new AdoptedLoadedScene(scene);
                    var entry = new SceneEntry(reference, null, null) { LoadedHandle = handle };
                    var context = handle.Entrypoint?.CreateEnterContext(reference, SceneTransitionMode.Reset, null, null, null);

                    _stack.Add(entry);
                    handle.Activate();
                    await InvokeEnterGuardedAsync(handle.Entrypoint, context, cancellationToken);

                    succeeded = true;
                    return true;
                }
                finally
                {
                    EndTransition(succeeded);
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        void ThrowIfAnySceneEntered()
        {
            if (_stack.Count > 0)
            {
                throw new InvalidOperationException("A scene has already been entered. TryEnterLoadedSceneAsync can only adopt a scene before any transition has run.");
            }
        }

        static SceneLifetimeScope FindAdoptableScope(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
                return null;

            foreach (var root in scene.GetRootGameObjects())
            {
                var scope = root.GetComponentInChildren<SceneLifetimeScope>(true);
                if (scope != null && scope.Container != null)
                    return scope;
            }

            return null;
        }

        async UniTask ExitEntryAsync(SceneEntry entry, SceneTransitionMode mode, SceneReference to, CancellationToken cancellationToken)
        {
            if (entry.LoadedHandle?.Entrypoint is { } entrypoint)
            {
                _operationInProgress.Value = true;
                try
                {
                    await entrypoint.ExitAsync(new SceneExitContext(entry.Scene, mode, to), cancellationToken);
                }
                finally
                {
                    _operationInProgress.Value = false;
                }
            }
        }

        async UniTask InvokeEnterGuardedAsync(SceneEntrypoint entrypoint, SceneEnterContext context, CancellationToken cancellationToken)
        {
            if (context is null)
                return;

            _operationInProgress.Value = true;
            try
            {
                await entrypoint.InvokeEnterAsync(context, cancellationToken);
            }
            finally
            {
                _operationInProgress.Value = false;
            }
        }

        object CaptureStateGuarded(SceneEntrypoint entrypoint)
        {
            if (entrypoint is null)
                return null;

            _operationInProgress.Value = true;
            try
            {
                return entrypoint.InvokeCaptureState();
            }
            finally
            {
                _operationInProgress.Value = false;
            }
        }

        static async UniTask UnloadQuietlyAsync(ILoadedScene loaded)
        {
            try
            {
                await loaded.UnloadAsync();
            }
            catch { }
        }

        static async UniTask<bool> TryUnloadAsync(ILoadedScene loaded)
        {
            try
            {
                await loaded.UnloadAsync();
                return true;
            }
            catch
            {
                return false;
            }
        }

        void BeginTransition()
        {
            _progressSink.Reset();
            SetTransitionProgress(0f);
            if (!_isTransitioningState.Value)
                _isTransitioningState.Value = true;
        }

        void EndTransition(bool completed)
        {
            SetTransitionProgress(completed ? 1f : 0f);
            if (_isTransitioningState.Value)
                _isTransitioningState.Value = false;
        }

        void SetTransitionProgress(float value)
        {
            if (_transitionProgressState.Value != value)
                _transitionProgressState.Value = value;
        }

        sealed class TransitionProgressSink : IProgress<float>
        {
            readonly SceneNavigator _owner;
            float _reported;

            public TransitionProgressSink(SceneNavigator owner) => _owner = owner;

            public void Reset() => _reported = 0f;

            public void Report(float value)
            {
                if (value < 0f)
                    value = 0f;
                else if (value > 1f)
                    value = 1f;
                if (value <= _reported)
                    return;
                _reported = value;
                _owner.SetTransitionProgress(value);
            }
        }

        async UniTask<ILoadedScene> LoadForTransitionAsync(SceneReference scene, IInstaller paramInstaller, CancellationToken cancellationToken)
        {
            ILoadedScene loaded;
            try
            {
                loaded = await LoadOrThrowReleasingGateOnFailureAsync(scene, paramInstaller, cancellationToken);
            }
            catch
            {
                EndTransition(completed: false);
                throw;
            }

            _progressSink.Report(1f);
            return loaded;
        }

        async UniTask AcquireGateAsync(CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken);
        }

        async UniTask<ILoadedScene> LoadOrThrowReleasingGateOnFailureAsync(SceneReference scene, IInstaller paramInstaller, CancellationToken cancellationToken)
        {
            var raceState = new LoadRaceState();
            try
            {
                return await LoadWithCancellationRaceAsync(scene, paramInstaller, cancellationToken, raceState);
            }
            catch
            {
                // 例外の型では呼び出し側のキャンセルとローダー側のキャンセルを区別できないため、解放の判断は競合の結果で決める。手放しが勝ったときだけ所有権は観測側にあり、ここでは解放しない
                if (!raceState.WasGivenUp)
                    _gate.Release();
                throw;
            }
        }

        // UniTaskは同じインスタンスを複数箇所からawaitできないため、ロードのawaitはObserveLoadOnceAsyncの中の1箇所だけにする
        async UniTask<ILoadedScene> LoadWithCancellationRaceAsync(SceneReference scene, IInstaller paramInstaller, CancellationToken cancellationToken, LoadRaceState raceState)
        {
            var loadTask = _loader.LoadAsync(scene, paramInstaller, _progressSink);

            if (!cancellationToken.CanBeCanceled)
            {
                return await loadTask;
            }

            var completionSource = new UniTaskCompletionSource<ILoadedScene>();
            ObserveLoadOnceAsync(loadTask, completionSource, raceState).Forget();

            var (cancelSignal, registration) = cancellationToken.ToUniTask();
            try
            {
                var (hasResultLeft, loaded) = await UniTask.WhenAny(completionSource.Task, cancelSignal);
                if (hasResultLeft)
                {
                    return loaded;
                }
            }
            finally
            {
                registration.Dispose();
            }

            if (!raceState.TryGiveUp())
            {
                return await completionSource.Task;
            }

            throw new OperationCanceledException(cancellationToken);
        }

        sealed class LoadRaceState
        {
            const int Pending = 0;
            const int Delivered = 1;
            const int GaveUp = 2;

            int _outcome = Pending;

            public bool WasGivenUp => Volatile.Read(ref _outcome) == GaveUp;

            public bool TryDeliver() => Interlocked.CompareExchange(ref _outcome, Delivered, Pending) == Pending;

            public bool TryGiveUp() => Interlocked.CompareExchange(ref _outcome, GaveUp, Pending) == Pending;
        }

        async UniTaskVoid ObserveLoadOnceAsync(UniTask<ILoadedScene> loadTask, UniTaskCompletionSource<ILoadedScene> completionSource, LoadRaceState raceState)
        {
            ILoadedScene loaded;
            try
            {
                loaded = await loadTask;
            }
            catch (Exception ex)
            {
                if (raceState.TryDeliver())
                {
                    completionSource.TrySetException(ex);
                }
                else
                {
                    _gate.Release();
                }
                return;
            }

            if (raceState.TryDeliver())
            {
                completionSource.TrySetResult(loaded);
            }
            else
            {
                try
                {
                    await UnloadQuietlyAsync(loaded);
                }
                finally
                {
                    _gate.Release();
                }
            }
        }

        void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(SceneNavigator));
        }

        void ThrowIfReentrantOperation()
        {
            if (_operationInProgress.Value)
            {
                throw new InvalidOperationException("A scene transition cannot be started from inside a scene lifecycle callback " + "(EnterAsync, ExitAsync, or CaptureState). The current transition already holds " + "the gate, so a nested transition would deadlock. Start the transition after the " + "current one has completed instead.");
            }
        }

        // 同期メソッドではawaitできないため、Disposeではロード済みシーンをアンロードしない
        public void Dispose()
        {
            _disposed = true;
            _isTransitioningState.Dispose();
            _transitionProgressState.Dispose();
        }

        SceneEntry TakePreserved(SceneReference scene)
        {
            for (var i = 0; i < _preserved.Count; i++)
            {
                var entry = _preserved[i];
                if (entry.LoadedHandle is not null && entry.Scene.ToString() == scene.ToString())
                {
                    _preserved.RemoveAt(i);
                    return entry;
                }
            }
            return null;
        }

        async UniTask UnloadPreservedAsync()
        {
            for (var i = _preserved.Count - 1; i >= 0; i--)
            {
                var preserved = _preserved[i];
                if (preserved.LoadedHandle is { } handle)
                {
                    await handle.UnloadAsync();
                    preserved.LoadedHandle = null;
                }
                _preserved.RemoveAt(i);
            }
        }
    }
}
