using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace UnityKits.Navigation
{
    public sealed class SceneNavigatorBuilder
    {
        private readonly ISceneBackend _backend;
        private ILogger<SceneNavigator>? _logger;
        private SceneLoadOptions _defaultOptions;

        internal SceneNavigatorBuilder(ISceneBackend backend)
        {
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        }

        public SceneNavigatorBuilder WithLogger(ILogger<SceneNavigator>? logger)
        {
            _logger = logger;
            return this;
        }

        public SceneNavigatorBuilder WithDefaultOptions(SceneLoadOptions options)
        {
            _defaultOptions = options;
            return this;
        }

        public SceneNavigatorBuilder WithDefaultPhysicsMode(ScenePhysicsMode physicsMode)
        {
            _defaultOptions = _defaultOptions.WithPhysicsMode(physicsMode);
            return this;
        }

        public SceneNavigatorBuilder WithDefaultPriority(int? priority)
        {
            _defaultOptions = _defaultOptions.WithPriority(priority);
            return this;
        }

        public SceneNavigator Build() => new(_backend, _defaultOptions, _logger);
    }

    public sealed class SceneNavigator : ISceneNavigator, IDisposable
    {
        private const int GateInitialCount = 1;
        private const int GateMaxCount = 1;
        private const int MinimumEntriesForPop = 2;
        private const int HistoryPreviousOffset = 2;
        private const float MinProgress = 0f;
        private const float MaxProgress = 1f;
        private const int LogEventTransitionCompleted = 1;

        private static readonly Action<ILogger, string, string, Exception?> _logTransitionCompleted =
            LoggerMessage.Define<string, string>(
                LogLevel.Debug,
                new EventId(LogEventTransitionCompleted, nameof(SceneNavigator)),
                "Scene transition {Operation} completed for {Scene}."
            );

        private readonly ISceneBackend _backend;
        private readonly SceneLoadOptions _defaultOptions;
        private readonly ILogger<SceneNavigator> _logger;
        private readonly SemaphoreSlim _gate = new(GateInitialCount, GateMaxCount);
        private readonly AsyncLocal<bool> _operationInProgress = new();
        private readonly List<SceneEntry> _stack = new();
        private readonly List<SceneEntry> _preserved = new();
        private TransitionProgressSink? _activeProgressSink;
        private int _transitionGeneration;
        private bool _isTransitioning;
        private float _transitionProgress;
        private int _disposed;

#if UNITY_5_3_OR_NEWER
        public SceneNavigator(ILogger<SceneNavigator>? logger = null)
            : this(Unity.UnitySceneLoader.Shared, default, logger) { }

        public SceneNavigator(SceneLoadOptions defaultOptions, ILogger<SceneNavigator>? logger = null)
            : this(Unity.UnitySceneLoader.Shared, defaultOptions, logger) { }

        public static SceneNavigatorBuilder Create() => new(Unity.UnitySceneLoader.Shared);
#endif

        public SceneNavigator(ISceneBackend backend, ILogger<SceneNavigator>? logger = null)
            : this(backend, default, logger) { }

        public SceneNavigator(
            ISceneBackend backend,
            SceneLoadOptions defaultOptions,
            ILogger<SceneNavigator>? logger = null
        )
        {
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
            _defaultOptions = defaultOptions;
            _logger = logger ?? NullLogger<SceneNavigator>.Instance;
        }

        public static SceneNavigatorBuilder Create(ISceneBackend backend) => new(backend);

        public int Count => _stack.Count;

        public bool CanGoBack => _stack.Count >= MinimumEntriesForPop;

        public SceneSource? Current => _stack.Count > 0 ? _stack[^1].Scene : null;

        public IReadOnlyList<SceneSource> Stack => CreateStackSnapshot();

        public bool IsTransitioning => _isTransitioning;

        public float TransitionProgress => _transitionProgress;

        public event Action<bool>? IsTransitioningChanged;

        public event Action<float>? TransitionProgressChanged;

        public event Action<IReadOnlyList<SceneSource>>? StackChanged;

        public event Action<SceneTransitionEvent>? TransitionCompleted;

        public ValueTask PushAsync(SceneSource scene, CancellationToken cancellationToken = default) =>
            PushAsync(scene, new SceneLoadRequest(_defaultOptions), cancellationToken);

        public ValueTask PushAsync<TArg>(
            SceneSource scene,
            TArg argument,
            CancellationToken cancellationToken = default
        )
            where TArg : notnull
        {
            if (argument is null)
                throw new ArgumentNullException(nameof(argument));

            return PushAsync(scene, new SceneLoadRequest(_defaultOptions, argument, typeof(TArg)), cancellationToken);
        }

        public ValueTask PushAsync(
            SceneSource scene,
            SceneLoadRequest request,
            CancellationToken cancellationToken = default
        ) => PushCoreAsync(scene, MergeDefaultOptions(request), cancellationToken);

        public ValueTask ReplaceAsync(SceneSource scene, CancellationToken cancellationToken = default) =>
            ReplaceAsync(scene, new SceneLoadRequest(_defaultOptions), cancellationToken);

        public ValueTask ReplaceAsync<TArg>(
            SceneSource scene,
            TArg argument,
            CancellationToken cancellationToken = default
        )
            where TArg : notnull
        {
            if (argument is null)
                throw new ArgumentNullException(nameof(argument));

            return ReplaceAsync(
                scene,
                new SceneLoadRequest(_defaultOptions, argument, typeof(TArg)),
                cancellationToken
            );
        }

        public ValueTask ReplaceAsync(
            SceneSource scene,
            SceneLoadRequest request,
            CancellationToken cancellationToken = default
        ) => ReplaceCoreAsync(scene, MergeDefaultOptions(request), cancellationToken);

        public ValueTask ResetAsync(SceneSource scene, CancellationToken cancellationToken = default) =>
            ResetAsync(scene, new SceneLoadRequest(_defaultOptions), cancellationToken);

        public ValueTask ResetAsync<TArg>(
            SceneSource scene,
            TArg argument,
            CancellationToken cancellationToken = default
        )
            where TArg : notnull
        {
            if (argument is null)
                throw new ArgumentNullException(nameof(argument));

            return ResetAsync(scene, new SceneLoadRequest(_defaultOptions, argument, typeof(TArg)), cancellationToken);
        }

        public ValueTask ResetAsync(
            SceneSource scene,
            SceneLoadRequest request,
            CancellationToken cancellationToken = default
        ) => ResetCoreAsync(scene, MergeDefaultOptions(request), cancellationToken);

        public async ValueTask PopAsync(CancellationToken cancellationToken = default) =>
            await PopCoreAsync(throwIfCannotGoBack: true, cancellationToken);

        public ValueTask<bool> TryPopAsync(CancellationToken cancellationToken = default) =>
            PopCoreAsync(throwIfCannotGoBack: false, cancellationToken);

        public async ValueTask PopToAsync(SceneSource scene, CancellationToken cancellationToken = default)
        {
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));

            if (!await PopToCoreAsync(scene, cancellationToken))
            {
                throw new InvalidOperationException(
                    $"Cannot pop to scene '{scene.Name}': it was not found in the navigation history."
                );
            }
        }

        public ValueTask<bool> TryPopToAsync(SceneSource scene, CancellationToken cancellationToken = default)
        {
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));

            return PopToCoreAsync(scene, cancellationToken);
        }

        public async ValueTask TrimHistoryAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            var trimmed = false;
            var succeeded = false;
            try
            {
                while (_stack.Count >= MinimumEntriesForPop)
                {
                    var entry = _stack[^HistoryPreviousOffset];
                    if (entry.LoadedHandle is { } handle)
                    {
                        await ExitEntryAsync(entry, NavigationMode.Reset, _stack[^1].Scene, cancellationToken);
                        await handle.UnloadAsync();
                        entry.LoadedHandle = null;
                    }

                    _stack.RemoveAt(_stack.Count - HistoryPreviousOffset);
                    trimmed = true;
                }

                await UnloadPreservedAsync();
                succeeded = true;
            }
            finally
            {
                _gate.Release();
                if (!succeeded && trimmed)
                {
                    NotifyStackChangedSafe();
                }
            }

            if (trimmed)
            {
                NotifyStackChanged();
            }
        }

        public ValueTask<bool> TryGoBackAsync(CancellationToken cancellationToken = default) =>
            TryGoBackAsync(skipScreenNavigator: null, cancellationToken);

        internal async ValueTask<bool> TryGoBackAsync(
            IScreenNavigator? skipScreenNavigator,
            CancellationToken cancellationToken
        )
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            var gateTransferred = false;
            try
            {
                if (_stack.Count == 0)
                    return false;

                var top = _stack[^1];

                if (
                    top.LoadedHandle?.ScreenNavigator is { } screenNavigator
                    && !ReferenceEquals(screenNavigator, skipScreenNavigator)
                )
                {
                    bool handledByScreen;
                    _operationInProgress.Value = true;
                    try
                    {
                        handledByScreen = await screenNavigator.TryGoBackAsync(cancellationToken);
                    }
                    finally
                    {
                        _operationInProgress.Value = false;
                    }

                    if (handledByScreen)
                        return true;
                }

                if (top.LoadedHandle?.Handler is { } handler)
                {
                    BackHandling result;
                    _operationInProgress.Value = true;
                    try
                    {
                        result = await handler.OnBackAsync(cancellationToken);
                    }
                    finally
                    {
                        _operationInProgress.Value = false;
                    }

                    if (result == BackHandling.Handled)
                        return true;
                }

                gateTransferred = true;
                return await PopWithGateHeldAsync(throwIfCannotGoBack: false, cancellationToken);
            }
            finally
            {
                if (!gateTransferred)
                {
                    _gate.Release();
                }
            }
        }

        public void Dispose()
        {
            // SemaphoreSlim の破棄はキャンセル後の遅延解放 (ObserveLoadOnceAsync) と競合するため行わない
            Interlocked.Exchange(ref _disposed, 1);
            IsTransitioningChanged = null;
            TransitionProgressChanged = null;
            StackChanged = null;
            TransitionCompleted = null;
        }

        private SceneLoadRequest MergeDefaultOptions(SceneLoadRequest request)
        {
            var opts = request.Options;
            var hasExplicitPhysicsMode = opts.HasExplicitPhysicsMode || opts.PhysicsMode != ScenePhysicsMode.None;
            var physicsMode = hasExplicitPhysicsMode ? opts.PhysicsMode : _defaultOptions.PhysicsMode;
            var priority = opts.Priority ?? _defaultOptions.Priority;
            return new SceneLoadRequest(
                new SceneLoadOptions
                {
                    PhysicsMode = physicsMode,
                    Priority = priority,
                    HasExplicitPhysicsMode = hasExplicitPhysicsMode || _defaultOptions.HasExplicitPhysicsMode,
                },
                request.Argument,
                request.ArgumentType
            );
        }

        private async ValueTask PushCoreAsync(
            SceneSource scene,
            SceneLoadRequest request,
            CancellationToken cancellationToken
        )
        {
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            BeginTransitionOrReleaseGate();
            var newEntry = new SceneEntry(scene, request);
            var loaded = await LoadForTransitionAsync(scene, request, cancellationToken);

            var committed = false;
            var succeeded = false;
            SceneSource? previousScene = null;
            try
            {
                newEntry.LoadedHandle = loaded;
                var previousTop = _stack.Count > 0 ? _stack[^1] : null;
                previousScene = previousTop?.Scene;
                var context = loaded.Handler is null
                    ? null
                    : new SceneEnterContext(scene, NavigationMode.Push, previousScene, null, request.Argument);

                if (previousTop is { LoadedHandle: { } previousHandle })
                {
                    previousTop.CapturedState = CaptureStateGuarded(previousHandle.Handler);
                    await ExitEntryAsync(previousTop, NavigationMode.Push, scene, cancellationToken);
                    await previousHandle.UnloadAsync();
                    previousTop.LoadedHandle = null;
                }

                _stack.Add(newEntry);
                committed = true;
                loaded.Activate();
                await InvokeEnterGuardedAsync(loaded.Handler, context, cancellationToken);
                _logTransitionCompleted(_logger, nameof(NavigationMode.Push), scene.Name, null);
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
                FinishTransitionAndReleaseGate(succeeded, committed);
            }

            NotifyStackChanged();
            NotifyTransitionCompleted(NavigationMode.Push, previousScene, scene);
        }

        private async ValueTask ReplaceCoreAsync(
            SceneSource scene,
            SceneLoadRequest request,
            CancellationToken cancellationToken
        )
        {
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            if (_stack.Count == 0)
            {
                _gate.Release();
                throw new InvalidOperationException("Cannot replace: the stack is empty. Call ResetAsync first.");
            }

            BeginTransitionOrReleaseGate();

            var newEntry = new SceneEntry(scene, request);
            var loaded = await LoadForTransitionAsync(scene, request, cancellationToken);

            var committed = false;
            var succeeded = false;
            SceneSource? previousScene = null;
            try
            {
                newEntry.LoadedHandle = loaded;
                var previousTop = _stack[^1];
                previousScene = previousTop.Scene;
                var context = loaded.Handler is null
                    ? null
                    : new SceneEnterContext(scene, NavigationMode.Replace, previousScene, null, request.Argument);

                if (previousTop.LoadedHandle is { } previousHandle)
                {
                    await ExitEntryAsync(previousTop, NavigationMode.Replace, scene, cancellationToken);
                    await previousHandle.UnloadAsync();
                    previousTop.LoadedHandle = null;
                }

                _stack[^1] = newEntry;
                committed = true;
                loaded.Activate();
                await InvokeEnterGuardedAsync(loaded.Handler, context, cancellationToken);
                _logTransitionCompleted(_logger, nameof(NavigationMode.Replace), scene.Name, null);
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
                FinishTransitionAndReleaseGate(succeeded, committed);
            }

            NotifyStackChanged();
            NotifyTransitionCompleted(NavigationMode.Replace, previousScene, scene);
        }

        private async ValueTask ResetCoreAsync(
            SceneSource scene,
            SceneLoadRequest request,
            CancellationToken cancellationToken
        )
        {
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            BeginTransitionOrReleaseGate();
            var newEntry = new SceneEntry(scene, request);
            var loaded = await LoadForTransitionAsync(scene, request, cancellationToken);

            var committed = false;
            var stackMutated = false;
            var succeeded = false;
            SceneSource? previousScene = null;
            try
            {
                newEntry.LoadedHandle = loaded;
                var previousTop = _stack.Count > 0 ? _stack[^1] : null;
                previousScene = previousTop?.Scene;
                var context = loaded.Handler is null
                    ? null
                    : new SceneEnterContext(scene, NavigationMode.Reset, previousScene, null, request.Argument);

                while (_stack.Count > 0)
                {
                    var top = _stack[^1];
                    if (top.LoadedHandle is { } handle)
                    {
                        await ExitEntryAsync(top, NavigationMode.Reset, scene, cancellationToken);
                        await handle.UnloadAsync();
                        top.LoadedHandle = null;
                    }

                    _stack.RemoveAt(_stack.Count - 1);
                    stackMutated = true;
                }

                await UnloadPreservedAsync();

                _stack.Add(newEntry);
                committed = true;
                stackMutated = true;
                loaded.Activate();
                await InvokeEnterGuardedAsync(loaded.Handler, context, cancellationToken);
                _logTransitionCompleted(_logger, nameof(NavigationMode.Reset), scene.Name, null);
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
                FinishTransitionAndReleaseGate(succeeded, stackMutated);
            }

            NotifyStackChanged();
            NotifyTransitionCompleted(NavigationMode.Reset, previousScene, scene);
        }

        private async ValueTask<bool> PopCoreAsync(bool throwIfCannotGoBack, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            return await PopWithGateHeldAsync(throwIfCannotGoBack, cancellationToken);
        }

        private async ValueTask<bool> PopToCoreAsync(SceneSource targetScene, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            ThrowIfReentrantOperation();

            await AcquireGateAsync(cancellationToken);
            var targetIndex = FindLastIndex(targetScene);
            if (targetIndex < 0)
            {
                _gate.Release();
                return false;
            }

            if (targetIndex == _stack.Count - 1)
            {
                _gate.Release();
                return true;
            }

            BeginTransitionOrReleaseGate();

            var outgoing = _stack[^1];
            var target = _stack[targetIndex];
            var loadedNow = false;
            if (target.LoadedHandle is null)
            {
                target.LoadedHandle = await LoadForTransitionAsync(target.Scene, target.Request, cancellationToken);
                loadedNow = true;
            }

            var stackMutated = false;
            var succeeded = false;
            try
            {
                var targetHandle = target.LoadedHandle;
                var context = targetHandle.Handler is null
                    ? null
                    : new SceneEnterContext(
                        target.Scene,
                        NavigationMode.Back,
                        outgoing.Scene,
                        target.CapturedState,
                        target.Request.Argument
                    );

                try
                {
                    await ExitEntryAsync(outgoing, NavigationMode.Back, target.Scene, cancellationToken);
                }
                catch
                {
                    if (loadedNow && await TryUnloadAsync(targetHandle))
                    {
                        target.LoadedHandle = null;
                    }

                    throw;
                }

                List<SceneEntry>? entriesToUnload = null;
                for (var i = _stack.Count - 1; i > targetIndex; i--)
                {
                    var intermediate = _stack[i];
                    _stack.RemoveAt(i);
                    stackMutated = true;
                    if (intermediate.LoadedHandle is not null)
                    {
                        entriesToUnload ??= new List<SceneEntry>();
                        entriesToUnload.Add(intermediate);
                    }
                }

                targetHandle.Activate();

                if (entriesToUnload is not null)
                {
                    Exception? unloadException = null;
                    for (var i = 0; i < entriesToUnload.Count; i++)
                    {
                        var entry = entriesToUnload[i];
                        if (entry.LoadedHandle is not { } handle)
                            continue;

                        try
                        {
                            await handle.UnloadAsync();
                            entry.LoadedHandle = null;
                        }
                        catch (Exception ex)
                        {
                            _preserved.Add(entry);
                            unloadException ??= ex;
                        }
                    }

                    if (unloadException is not null)
                    {
                        ExceptionDispatchInfo.Capture(unloadException).Throw();
                    }
                }

                target.CapturedState = null;
                await InvokeEnterGuardedAsync(targetHandle.Handler, context, cancellationToken);
                _logTransitionCompleted(_logger, nameof(NavigationMode.Back), target.Scene.Name, null);
                succeeded = true;
            }
            finally
            {
                FinishTransitionAndReleaseGate(succeeded, stackMutated);
            }

            NotifyStackChanged();
            NotifyTransitionCompleted(NavigationMode.Back, outgoing.Scene, target.Scene);
            return true;
        }

        private async ValueTask<bool> PopWithGateHeldAsync(
            bool throwIfCannotGoBack,
            CancellationToken cancellationToken
        )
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

            BeginTransitionOrReleaseGate();

            var outgoing = _stack[^1];
            var target = _stack[^HistoryPreviousOffset];

            var loadedNow = false;
            if (target.LoadedHandle is null)
            {
                target.LoadedHandle = await LoadForTransitionAsync(target.Scene, target.Request, cancellationToken);
                loadedNow = true;
            }

            var stackMutated = false;
            var succeeded = false;
            try
            {
                var targetHandle = target.LoadedHandle;
                var context = targetHandle.Handler is null
                    ? null
                    : new SceneEnterContext(
                        target.Scene,
                        NavigationMode.Back,
                        outgoing.Scene,
                        target.CapturedState,
                        target.Request.Argument
                    );

                try
                {
                    await ExitEntryAsync(outgoing, NavigationMode.Back, target.Scene, cancellationToken);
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
                stackMutated = true;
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
                await InvokeEnterGuardedAsync(targetHandle.Handler, context, cancellationToken);
                _logTransitionCompleted(_logger, nameof(NavigationMode.Back), target.Scene.Name, null);

                succeeded = true;
            }
            finally
            {
                FinishTransitionAndReleaseGate(succeeded, stackMutated);
            }

            NotifyStackChanged();
            NotifyTransitionCompleted(NavigationMode.Back, outgoing.Scene, target.Scene);
            return true;
        }

        private async ValueTask ExitEntryAsync(
            SceneEntry entry,
            NavigationMode mode,
            SceneSource? to,
            CancellationToken cancellationToken
        )
        {
            var loaded = entry.LoadedHandle;
            if (loaded is null)
                return;

            _operationInProgress.Value = true;
            try
            {
                if (loaded.Handler is { } handler)
                {
                    await handler.OnExitAsync(new SceneExitContext(entry.Scene, mode, to), cancellationToken);
                }

                if (loaded.ScreenNavigator is IAsyncDisposable disposableScreens)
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

        private async ValueTask InvokeEnterGuardedAsync(
            SceneHandler? handler,
            SceneEnterContext? context,
            CancellationToken cancellationToken
        )
        {
            if (handler is null || context is null)
                return;

            _operationInProgress.Value = true;
            try
            {
                await handler.OnEnterAsync(context, cancellationToken);
            }
            finally
            {
                _operationInProgress.Value = false;
            }
        }

        private object? CaptureStateGuarded(SceneHandler? handler)
        {
            if (handler is null)
                return null;

            _operationInProgress.Value = true;
            try
            {
                return handler.CaptureStateInternal();
            }
            finally
            {
                _operationInProgress.Value = false;
            }
        }

        private static async ValueTask UnloadQuietlyAsync(ISceneHandle loaded)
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

        private static async ValueTask<bool> TryUnloadAsync(ISceneHandle loaded)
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

        private void BeginTransitionOrReleaseGate()
        {
            try
            {
                var generation = Interlocked.Increment(ref _transitionGeneration);
                _activeProgressSink = new TransitionProgressSink(this, generation);
                SetTransitionProgress(MinProgress);
                SetIsTransitioning(true);
            }
            catch
            {
                EndTransitionSafe(completed: false);
                _gate.Release();
                throw;
            }
        }

        private void FinishTransitionAndReleaseGate(bool completed, bool stackMutated)
        {
            var endTransitionFailed = false;
            try
            {
                if (completed)
                {
                    EndTransition(completed: true);
                }
                else
                {
                    EndTransitionSafe(completed: false);
                }
            }
            catch
            {
                endTransitionFailed = true;
                throw;
            }
            finally
            {
                _gate.Release();
                if ((!completed || endTransitionFailed) && stackMutated)
                {
                    NotifyStackChangedSafe();
                }
            }
        }

        private void EndTransition(bool completed)
        {
            Interlocked.Increment(ref _transitionGeneration);
            _activeProgressSink = null;

            var targetProgress = completed ? MaxProgress : MinProgress;
            var progressChanged = _transitionProgress != targetProgress;
            var transitioningChanged = _isTransitioning;
            _transitionProgress = targetProgress;
            _isTransitioning = false;

            if (progressChanged)
            {
                try
                {
                    TransitionProgressChanged?.Invoke(targetProgress);
                }
                finally
                {
                    if (transitioningChanged)
                    {
                        IsTransitioningChanged?.Invoke(false);
                    }
                }

                return;
            }

            if (transitioningChanged)
            {
                IsTransitioningChanged?.Invoke(false);
            }
        }

        private void EndTransitionSafe(bool completed)
        {
            try
            {
                EndTransition(completed);
            }
            catch
            {
                // 遷移失敗時の後始末イベント例外で元の例外を覆い隠さない
            }
        }

        private void SetIsTransitioning(bool value)
        {
            if (_isTransitioning == value)
                return;

            _isTransitioning = value;
            IsTransitioningChanged?.Invoke(value);
        }

        private void SetTransitionProgress(float value)
        {
            if (_transitionProgress == value)
                return;

            _transitionProgress = value;
            TransitionProgressChanged?.Invoke(value);
        }

        private void NotifyStackChanged()
        {
            if (StackChanged is { } handler)
            {
                handler.Invoke(CreateStackSnapshot());
            }
        }

        private void NotifyStackChangedSafe()
        {
            try
            {
                NotifyStackChanged();
            }
            catch
            {
                // 遷移失敗時のスタック同期通知例外で元の例外を覆い隠さない
            }
        }

        private void NotifyTransitionCompleted(NavigationMode mode, SceneSource? from, SceneSource? to)
        {
            TransitionCompleted?.Invoke(new SceneTransitionEvent(mode, from, to, _stack.Count));
        }

        private SceneSource[] CreateStackSnapshot()
        {
            if (_stack.Count == 0)
                return Array.Empty<SceneSource>();

            var snapshot = new SceneSource[_stack.Count];
            for (var i = 0; i < _stack.Count; i++)
            {
                snapshot[i] = _stack[i].Scene;
            }

            return snapshot;
        }

        private int FindLastIndex(SceneSource scene)
        {
            for (var i = _stack.Count - 1; i >= 0; i--)
            {
                if (Equals(_stack[i].Scene, scene))
                    return i;
            }

            return -1;
        }

        private sealed class TransitionProgressSink : IProgress<float>
        {
            private readonly SceneNavigator _owner;
            private readonly int _generation;
            private float _reported;

            public TransitionProgressSink(SceneNavigator owner, int generation)
            {
                _owner = owner;
                _generation = generation;
            }

            public void Report(float value)
            {
                if (Volatile.Read(ref _owner._transitionGeneration) != _generation)
                    return;
                if (float.IsNaN(value))
                    return;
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

        private async ValueTask<ISceneHandle> LoadForTransitionAsync(
            SceneSource scene,
            SceneLoadRequest request,
            CancellationToken cancellationToken
        )
        {
            var progressSink = _activeProgressSink;
            ISceneHandle loaded;
            try
            {
                loaded = await LoadOrThrowReleasingGateOnFailureAsync(scene, request, progressSink, cancellationToken);
            }
            catch
            {
                EndTransitionSafe(completed: false);
                throw;
            }

            try
            {
                progressSink?.Report(MaxProgress);
            }
            catch
            {
                // 完了直前の進捗通知失敗でロード済みハンドルと遷移を壊さない
            }

            return loaded;
        }

        private async ValueTask AcquireGateAsync(CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken);
            if (Volatile.Read(ref _disposed) != 0)
            {
                _gate.Release();
                throw new ObjectDisposedException(nameof(SceneNavigator));
            }
        }

        private async ValueTask<ISceneHandle> LoadOrThrowReleasingGateOnFailureAsync(
            SceneSource scene,
            SceneLoadRequest request,
            IProgress<float>? progress,
            CancellationToken cancellationToken
        )
        {
            var raceState = new LoadRaceState();
            try
            {
                return await LoadWithCancellationRaceAsync(scene, request, progress, raceState, cancellationToken);
            }
            catch
            {
                if (!raceState.WasGivenUp)
                    _gate.Release();
                throw;
            }
        }

        private async ValueTask<ISceneHandle> LoadWithCancellationRaceAsync(
            SceneSource scene,
            SceneLoadRequest request,
            IProgress<float>? progress,
            LoadRaceState raceState,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            var loadTask = _backend.LoadAsync(scene, request, progress, CancellationToken.None);

            if (!cancellationToken.CanBeCanceled)
            {
                return await loadTask;
            }

            var completionSource = new TaskCompletionSource<ISceneHandle>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            _ = ObserveLoadOnceAsync(loadTask, completionSource, raceState);

            var cancelSource = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = cancellationToken.Register(
                static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
                cancelSource
            );

            var winner = await Task.WhenAny(completionSource.Task, cancelSource.Task);
            if (ReferenceEquals(winner, completionSource.Task))
            {
                return await completionSource.Task;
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

        private async Task ObserveLoadOnceAsync(
            ValueTask<ISceneHandle> loadTask,
            TaskCompletionSource<ISceneHandle> completionSource,
            LoadRaceState raceState
        )
        {
            ISceneHandle loaded;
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
            if (Volatile.Read(ref _disposed) != 0)
                throw new ObjectDisposedException(nameof(SceneNavigator));
        }

        private void ThrowIfReentrantOperation()
        {
            if (_operationInProgress.Value)
            {
                throw new InvalidOperationException(
                    "A scene transition cannot be started from inside a scene lifecycle callback."
                );
            }
        }

        private async ValueTask UnloadPreservedAsync()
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

        private sealed class SceneEntry
        {
            public SceneEntry(SceneSource scene, SceneLoadRequest request)
            {
                Scene = scene ?? throw new ArgumentNullException(nameof(scene));
                Request = request;
            }

            public SceneSource Scene { get; }

            public SceneLoadRequest Request { get; set; }

            public object? CapturedState { get; set; }

            public ISceneHandle? LoadedHandle { get; set; }
        }
    }
}
