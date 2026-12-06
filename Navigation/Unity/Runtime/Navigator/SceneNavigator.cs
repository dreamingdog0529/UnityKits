using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using R3;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation
{
    // 遷移の直列化はこのゲートで保証する。VContainerの静的スタック排他はSceneScopeLoadGateへ分離し、EnterAsync/ExitAsyncからの加算ロードと競合しないようにする
    public sealed class SceneNavigator : ISceneNavigator, IDisposable
    {
        private const int GateInitialCount = 1;
        private const int GateMaxCount = 1;
        private const int MinimumEntriesForPop = 2;
        private const int HistoryPreviousOffset = 2;
        private const float MinProgress = 0f;
        private const float MaxProgress = 1f;
        private const int LogEventTransitionCompleted = 1;

        private static readonly Action<ILogger, string, string, Exception?> _logTransitionCompleted = LoggerMessage.Define<string, string>(LogLevel.Debug, new EventId(LogEventTransitionCompleted, nameof(SceneNavigator)), "Scene transition {Operation} completed for {Scene}.");

        private readonly ISceneLoader _loader;
        private readonly ILogger<SceneNavigator> _logger;
        private readonly SemaphoreSlim _gate = new(GateInitialCount, GateMaxCount);
        private readonly AsyncLocal<bool> _operationInProgress = new();
        private readonly ReactiveProperty<bool> _isTransitioning = new(false);
        private readonly ReactiveProperty<float> _transitionProgress = new(MinProgress);
        private readonly TransitionProgressSink _progressSink;
        private readonly List<SceneEntry> _stack = new();
        private readonly List<SceneEntry> _preserved = new();
        private bool _disposed;

        public SceneNavigator(LifetimeScope root, ILogger<SceneNavigator>? logger = null)
            : this(new EnqueueScopeSceneLoader(root), logger) { }

        public SceneNavigator(LifetimeScope root, ISceneAdditiveLoader additiveLoader, ILogger<SceneNavigator>? logger = null)
            : this(new EnqueueScopeSceneLoader(root, additiveLoader ?? throw new ArgumentNullException(nameof(additiveLoader))), logger) { }

        internal SceneNavigator(ISceneLoader loader, ILogger<SceneNavigator>? logger = null)
        {
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _logger = logger ?? NullLogger<SceneNavigator>.Instance;
            _progressSink = new TransitionProgressSink(this);
        }

        public int Depth => _stack.Count;

        public SceneReference? Current => _stack.Count > 0 ? _stack[^1].Scene : null;

        public IReadOnlyList<SceneReference> History
        {
            get
            {
                var snapshot = new SceneReference[_stack.Count];
                for (var i = 0; i < _stack.Count; i++)
                {
                    snapshot[i] = _stack[i].Scene;
                }

                return snapshot;
            }
        }

        public ReadOnlyReactiveProperty<bool> IsTransitioning => _isTransitioning;

        public ReadOnlyReactiveProperty<float> TransitionProgress => _transitionProgress;

        public UniTask PushAsync(SceneReference scene, CancellationToken cancellationToken = default) => PushCoreAsync(scene, null, cancellationToken);

        public UniTask PushAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default)
            where TParam : notnull => PushCoreAsync(scene, MakeParamInstaller(param), cancellationToken);

        public UniTask ReplaceAsync(SceneReference scene, CancellationToken cancellationToken = default) => ReplaceCoreAsync(scene, null, cancellationToken);

        public UniTask ReplaceAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default)
            where TParam : notnull => ReplaceCoreAsync(scene, MakeParamInstaller(param), cancellationToken);

        public UniTask ResetToAsync(SceneReference scene, CancellationToken cancellationToken = default) => ResetToCoreAsync(scene, null, cancellationToken);

        public UniTask ResetToAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default)
            where TParam : notnull => ResetToCoreAsync(scene, MakeParamInstaller(param), cancellationToken);

        public UniTask PopAsync(CancellationToken cancellationToken = default) => PopCoreAsync(throwIfCannotGoBack: true, cancellationToken);

        public UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default) => PopCoreAsync(throwIfCannotGoBack: false, cancellationToken);

        public async UniTask ClearHistoryAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            try
            {
                while (_stack.Count >= MinimumEntriesForPop)
                {
                    var entry = _stack[^HistoryPreviousOffset];
                    if (entry.LoadedHandle is { } handle)
                    {
                        await ExitEntryAsync(entry, SceneTransitionMode.Reset, _stack[^1].Scene, cancellationToken);
                        await handle.UnloadAsync();
                        entry.LoadedHandle = null;
                    }

                    _stack.RemoveAt(_stack.Count - HistoryPreviousOffset);
                }

                await UnloadPreservedAsync();
            }
            finally
            {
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

            if (top.LoadedHandle?.ScreenNavigator is { } screenNavigator && await screenNavigator.HandleBackInputAsync(cancellationToken))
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

        // 同期メソッドではawaitできないため、Disposeではロード済みシーンをアンロードしない
        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _isTransitioning.Dispose();
            _transitionProgress.Dispose();
        }

        private static IInstaller MakeParamInstaller<TParam>(TParam param)
            where TParam : notnull
        {
            if (param is null)
                throw new ArgumentNullException(nameof(param));

            return new ParamInstaller<TParam>(param);
        }

        private sealed class ParamInstaller<TParam> : IInstaller
            where TParam : notnull
        {
            private readonly TParam _param;

            public ParamInstaller(TParam param) => _param = param;

            public void Install(IContainerBuilder builder) => builder.RegisterInstance(_param);
        }

        private async UniTask PushCoreAsync(SceneReference scene, IInstaller? paramInstaller, CancellationToken cancellationToken)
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
            if (reused is { LoadedHandle: { } reusedHandle })
            {
                newEntry = reused;
                newEntry.ParamInstaller = paramInstaller!;
                newEntry.CapturedState = null;
                loaded = reusedHandle;
            }
            else
            {
                // LifetimeScope.Enqueueにはnullを渡せないため、先にエントリを作り、直されたParamInstallerをロードへ渡す
                newEntry = new SceneEntry(scene, paramInstaller);
                loaded = await LoadForTransitionAsync(scene, newEntry.ParamInstaller, cancellationToken);
            }

            var committed = false;
            var succeeded = false;
            try
            {
                newEntry.LoadedHandle = loaded;
                var previousTop = _stack.Count > 0 ? _stack[^1] : null;
                var context = loaded.Entrypoint is null ? null : new SceneEnterContext(scene, SceneTransitionMode.Push, previousTop?.Scene, null);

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
                _logTransitionCompleted(_logger, nameof(SceneTransitionMode.Push), scene.Name, null);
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

        private async UniTask ReplaceCoreAsync(SceneReference scene, IInstaller? paramInstaller, CancellationToken cancellationToken)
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

            var newEntry = new SceneEntry(scene, paramInstaller);
            var loaded = await LoadForTransitionAsync(scene, newEntry.ParamInstaller, cancellationToken);

            var committed = false;
            var succeeded = false;
            try
            {
                newEntry.LoadedHandle = loaded;
                var previousTop = _stack[^1];
                var context = loaded.Entrypoint is null ? null : new SceneEnterContext(scene, SceneTransitionMode.Replace, previousTop.Scene, null);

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
                _logTransitionCompleted(_logger, nameof(SceneTransitionMode.Replace), scene.Name, null);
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

        private async UniTask ResetToCoreAsync(SceneReference scene, IInstaller? paramInstaller, CancellationToken cancellationToken)
        {
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            BeginTransition();
            var newEntry = new SceneEntry(scene, paramInstaller);
            var loaded = await LoadForTransitionAsync(scene, newEntry.ParamInstaller, cancellationToken);

            var committed = false;
            var succeeded = false;
            try
            {
                newEntry.LoadedHandle = loaded;
                var previousTop = _stack.Count > 0 ? _stack[^1] : null;
                var context = loaded.Entrypoint is null ? null : new SceneEnterContext(scene, SceneTransitionMode.Reset, previousTop?.Scene, null);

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
                _logTransitionCompleted(_logger, nameof(SceneTransitionMode.Reset), scene.Name, null);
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

        private async UniTask<bool> PopCoreAsync(bool throwIfCannotGoBack, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            return await PopWithGateHeldAsync(throwIfCannotGoBack, cancellationToken);
        }

        private async UniTask<bool> PopWithGateHeldAsync(bool throwIfCannotGoBack, CancellationToken cancellationToken)
        {
            if (_stack.Count < MinimumEntriesForPop)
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
            var target = _stack[^HistoryPreviousOffset];

            var loadedNow = false;
            if (target.LoadedHandle is null)
            {
                target.LoadedHandle = await LoadForTransitionAsync(target.Scene, target.ParamInstaller, cancellationToken);
                loadedNow = true;
            }

            var succeeded = false;
            try
            {
                var targetHandle = target.LoadedHandle;
                var context = targetHandle.Entrypoint is null ? null : new SceneEnterContext(target.Scene, SceneTransitionMode.Back, outgoing.Scene, target.CapturedState);

                try
                {
                    await ExitEntryAsync(outgoing, SceneTransitionMode.Back, target.Scene, cancellationToken);
                }
                catch
                {
                    if (loadedNow && await TryUnloadAsync(targetHandle))
                    {
                        target.LoadedHandle = null;
                    }

                    throw;
                }

                _stack.RemoveAt(_stack.Count - 1);
                targetHandle.Activate();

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
                await InvokeEnterGuardedAsync(targetHandle.Entrypoint, context, cancellationToken);
                _logTransitionCompleted(_logger, nameof(SceneTransitionMode.Back), target.Scene.Name, null);

                succeeded = true;
                return true;
            }
            finally
            {
                EndTransition(succeeded);
                _gate.Release();
            }
        }

        private async UniTask<bool> BackFallbackAsync(SceneEntry expectedTop, CancellationToken cancellationToken)
        {
            await AcquireGateAsync(cancellationToken);

            if (_stack.Count == 0 || _stack[^1] != expectedTop)
            {
                _gate.Release();
                return !_stack.Contains(expectedTop);
            }

            if (_stack.Count >= MinimumEntriesForPop)
            {
                return await PopWithGateHeldAsync(throwIfCannotGoBack: true, cancellationToken);
            }

            _gate.Release();
            return false;
        }

        private async UniTask ExitEntryAsync(SceneEntry entry, SceneTransitionMode mode, SceneReference? to, CancellationToken cancellationToken)
        {
            var loaded = entry.LoadedHandle;
            if (loaded is null)
                return;

            _operationInProgress.Value = true;
            try
            {
                if (loaded.Entrypoint is { } entrypoint)
                {
                    await entrypoint.ExitAsync(new SceneExitContext(entry.Scene, mode, to), cancellationToken);
                }

                if (loaded.ScreenNavigator is IUniTaskAsyncDisposable disposableScreens)
                {
                    await disposableScreens.DisposeAsync();
                }

                var cleanups = loaded.AsyncCleanups;
                for (var i = cleanups.Count - 1; i >= 0; i--)
                {
                    await cleanups[i].DisposeAsync();
                }
            }
            finally
            {
                _operationInProgress.Value = false;
            }
        }

        private async UniTask InvokeEnterGuardedAsync(SceneEntrypoint? entrypoint, SceneEnterContext? context, CancellationToken cancellationToken)
        {
            if (entrypoint is null || context is null)
                return;

            _operationInProgress.Value = true;
            try
            {
                await entrypoint.EnterAsync(context, cancellationToken);
            }
            finally
            {
                _operationInProgress.Value = false;
            }
        }

        private object? CaptureStateGuarded(SceneEntrypoint? entrypoint)
        {
            if (entrypoint is null)
                return null;

            _operationInProgress.Value = true;
            try
            {
                return entrypoint.CaptureStateInternal();
            }
            finally
            {
                _operationInProgress.Value = false;
            }
        }

        private static async UniTask UnloadQuietlyAsync(ILoadedScene loaded)
        {
            try
            {
                await loaded.UnloadAsync();
            }
            catch
            {
                // ロールバック時の解放失敗で元の例外を覆い隠さない
            }
        }

        private static async UniTask<bool> TryUnloadAsync(ILoadedScene loaded)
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

        private void BeginTransition()
        {
            _progressSink.Reset();
            SetTransitionProgress(MinProgress);
            if (!_isTransitioning.Value)
                _isTransitioning.Value = true;
        }

        private void EndTransition(bool completed)
        {
            SetTransitionProgress(completed ? MaxProgress : MinProgress);
            if (_isTransitioning.Value)
                _isTransitioning.Value = false;
        }

        private void SetTransitionProgress(float value)
        {
            if (_transitionProgress.Value != value)
                _transitionProgress.Value = value;
        }

        private sealed class TransitionProgressSink : IProgress<float>
        {
            private readonly SceneNavigator _owner;
            private float _reported;

            public TransitionProgressSink(SceneNavigator owner) => _owner = owner;

            public void Reset() => _reported = MinProgress;

            public void Report(float value)
            {
                if (value < MinProgress)
                    value = MinProgress;
                else if (value > MaxProgress)
                    value = MaxProgress;
                if (value <= _reported)
                    return;

                _reported = value;
                _owner.SetTransitionProgress(value);
            }
        }

        private async UniTask<ILoadedScene> LoadForTransitionAsync(SceneReference scene, IInstaller paramInstaller, CancellationToken cancellationToken)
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

            _progressSink.Report(MaxProgress);
            return loaded;
        }

        private async UniTask AcquireGateAsync(CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken);
        }

        private async UniTask<ILoadedScene> LoadOrThrowReleasingGateOnFailureAsync(SceneReference scene, IInstaller paramInstaller, CancellationToken cancellationToken)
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
        private async UniTask<ILoadedScene> LoadWithCancellationRaceAsync(SceneReference scene, IInstaller paramInstaller, CancellationToken cancellationToken, LoadRaceState raceState)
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

        private sealed class LoadRaceState
        {
            private const int Pending = 0;
            private const int Delivered = 1;
            private const int GaveUp = 2;

            private int _outcome = Pending;

            public bool WasGivenUp => Volatile.Read(ref _outcome) == GaveUp;

            public bool TryDeliver() => Interlocked.CompareExchange(ref _outcome, Delivered, Pending) == Pending;

            public bool TryGiveUp() => Interlocked.CompareExchange(ref _outcome, GaveUp, Pending) == Pending;
        }

        private async UniTaskVoid ObserveLoadOnceAsync(UniTask<ILoadedScene> loadTask, UniTaskCompletionSource<ILoadedScene> completionSource, LoadRaceState raceState)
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

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(SceneNavigator));
        }

        private void ThrowIfReentrantOperation()
        {
            if (_operationInProgress.Value)
            {
                throw new InvalidOperationException("A scene transition cannot be started from inside a scene lifecycle callback.");
            }
        }

        private SceneEntry? TakePreserved(SceneReference scene)
        {
            for (var i = 0; i < _preserved.Count; i++)
            {
                var entry = _preserved[i];
                if (entry.LoadedHandle is not null && Equals(entry.Scene, scene))
                {
                    _preserved.RemoveAt(i);
                    return entry;
                }
            }

            return null;
        }

        private async UniTask UnloadPreservedAsync()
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
