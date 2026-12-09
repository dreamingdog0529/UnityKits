using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Firebase.Core
{
    public sealed class FirebaseCoreService : IFirebaseCore, IDisposable
    {
        private readonly object _gate = new();
        private readonly IFirebaseBackend _backend;
        private readonly int _maxRetryAttempts;
        private readonly TimeSpan _retryDelay;
        private readonly TimeSpan? _timeout;
        private readonly Func<Exception, bool> _retryPredicate;
        private readonly Func<TimeSpan, CancellationToken, Task> _delayProvider;
        private readonly Action<FirebaseInitResult>? _failureHandler;
        private readonly CancellationTokenSource _disposeCts = new();
        private readonly List<ReadySubscription> _readyCallbacks = new();

        private FirebaseInitState _state = FirebaseInitState.NotStarted;
        private FirebaseInitResult? _lastResult;
        private TaskCompletionSource<FirebaseInitResult>? _inFlight;
        private int _totalRuns;
        private int _totalDependencyCheckAttempts;
        private int _dedupHits;
        private int _cacheHits;
        private int _totalFailures;
        private int _activeRunCount;
        private bool _disposed;
        private bool _disposeCtsDisposed;

        internal FirebaseCoreService(
            IFirebaseBackend backend,
            int maxRetryAttempts,
            TimeSpan retryDelay,
            TimeSpan? timeout,
            Func<Exception, bool> retryPredicate,
            Func<TimeSpan, CancellationToken, Task> delayProvider,
            Action<FirebaseInitResult>? failureHandler
        )
        {
            _backend = backend;
            _maxRetryAttempts = maxRetryAttempts;
            _retryDelay = retryDelay;
            _timeout = timeout;
            _retryPredicate = retryPredicate;
            _delayProvider = delayProvider;
            _failureHandler = failureHandler;
        }

        public FirebaseInitState State
        {
            get
            {
                lock (_gate)
                {
                    return _state;
                }
            }
        }

        public bool IsReady
        {
            get
            {
                lock (_gate)
                {
                    return !_disposed && _state == FirebaseInitState.Ready;
                }
            }
        }

        public bool IsDisposed
        {
            get
            {
                lock (_gate)
                {
                    return _disposed;
                }
            }
        }

        public FirebaseInitResult? LastResult
        {
            get
            {
                lock (_gate)
                {
                    return _lastResult;
                }
            }
        }

        public event Action<FirebaseInitState>? StateChanged;

        public event Action<FirebaseInitResult>? Initialized;

        public event Action<FirebaseInitResult>? InitializationFailed;

        public event Action<FirebaseCoreStats>? StatsChanged;

        public FirebaseCoreStats GetStats()
        {
            lock (_gate)
            {
                return CreateStatsLocked();
            }
        }

        public void StartBackgroundInitialization()
        {
            TaskCompletionSource<FirebaseInitResult>? tcsToStart = null;
            var stateChanged = false;
            FirebaseCoreStats? statsSnapshot = null;

            lock (_gate)
            {
                if (_disposed || _state == FirebaseInitState.Ready || _inFlight is not null)
                {
                    return;
                }

                tcsToStart = new TaskCompletionSource<FirebaseInitResult>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                _inFlight = tcsToStart;
                _activeRunCount++;
                _totalRuns++;
                if (_state != FirebaseInitState.Initializing)
                {
                    _state = FirebaseInitState.Initializing;
                    stateChanged = true;
                }

                statsSnapshot = CreateStatsLocked();
            }

            if (stateChanged)
            {
                RaiseEvent(StateChanged, FirebaseInitState.Initializing);
            }

            if (statsSnapshot.HasValue)
            {
                RaiseEvent(StatsChanged, statsSnapshot.Value);
            }

            _ = RunInitializationAsync(tcsToStart);
        }

        public ValueTask<FirebaseInitResult> EnsureInitializedAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new ValueTask<FirebaseInitResult>(Task.FromCanceled<FirebaseInitResult>(cancellationToken));
            }

            TaskCompletionSource<FirebaseInitResult>? inFlight = null;
            var startNew = false;
            var stateChanged = false;
            FirebaseInitResult? cachedReadyResult = null;
            FirebaseCoreStats? statsSnapshot = null;

            lock (_gate)
            {
                if (_disposed)
                {
                    return new ValueTask<FirebaseInitResult>(
                        FirebaseInitResult.Disabled("Firebase Core has been disposed.")
                    );
                }

                if (_state == FirebaseInitState.Ready && _lastResult.HasValue)
                {
                    _cacheHits++;
                    cachedReadyResult = _lastResult.Value;
                    statsSnapshot = CreateStatsLocked();
                }
                else
                {
                    if (_inFlight is null)
                    {
                        _inFlight = new TaskCompletionSource<FirebaseInitResult>(
                            TaskCreationOptions.RunContinuationsAsynchronously
                        );
                        _activeRunCount++;
                        _totalRuns++;
                        if (_state != FirebaseInitState.Initializing)
                        {
                            _state = FirebaseInitState.Initializing;
                            stateChanged = true;
                        }

                        startNew = true;
                    }
                    else
                    {
                        _dedupHits++;
                    }

                    inFlight = _inFlight;
                    statsSnapshot = CreateStatsLocked();
                }
            }

            if (cachedReadyResult.HasValue)
            {
                if (statsSnapshot.HasValue)
                {
                    RaiseEvent(StatsChanged, statsSnapshot.Value);
                }

                return new ValueTask<FirebaseInitResult>(cachedReadyResult.Value);
            }

            if (stateChanged)
            {
                RaiseEvent(StateChanged, FirebaseInitState.Initializing);
            }

            if (statsSnapshot.HasValue)
            {
                RaiseEvent(StatsChanged, statsSnapshot.Value);
            }

            if (startNew)
            {
                _ = RunInitializationAsync(inFlight!);
            }

            if (!cancellationToken.CanBeCanceled)
            {
                return new ValueTask<FirebaseInitResult>(inFlight!.Task);
            }

            return new ValueTask<FirebaseInitResult>(WaitWithCancellationAsync(inFlight!.Task, cancellationToken));
        }

        public ValueTask<bool> WaitUntilReadyAsync(CancellationToken cancellationToken = default)
        {
            var resultTask = EnsureInitializedAsync(cancellationToken);
            if (resultTask.IsCompletedSuccessfully)
            {
                return new ValueTask<bool>(resultTask.Result.IsSuccess);
            }

            return AwaitWaitUntilReadyAsync(resultTask);
        }

        public IDisposable OnReady(Action callback)
        {
            if (callback is null)
            {
                throw new ArgumentNullException(nameof(callback));
            }

            var invokeNow = false;
            ReadySubscription? subscription = null;

            lock (_gate)
            {
                if (_disposed)
                {
                    return NoOpDisposable.Instance;
                }

                if (_state == FirebaseInitState.Ready)
                {
                    invokeNow = true;
                }
                else
                {
                    subscription = new ReadySubscription(this, callback);
                    _readyCallbacks.Add(subscription);
                }
            }

            if (invokeNow)
            {
                InvokeSafely(callback);
                return NoOpDisposable.Instance;
            }

            return subscription ?? (IDisposable)NoOpDisposable.Instance;
        }

        public void Dispose()
        {
            var shouldCancel = false;
            var shouldDisposeCts = false;
            var shouldClearEvents = false;

            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                ClearReadyCallbacksLocked();
                shouldCancel = !_disposeCtsDisposed;
                if (_activeRunCount == 0)
                {
                    if (!_disposeCtsDisposed)
                    {
                        _disposeCtsDisposed = true;
                        shouldDisposeCts = true;
                    }

                    shouldClearEvents = true;
                }
            }

            if (shouldCancel)
            {
                try
                {
                    _disposeCts.Cancel();
                }
                catch (ObjectDisposedException) { }
            }

            if (shouldClearEvents)
            {
                ClearEventHandlers();
            }

            if (shouldDisposeCts)
            {
                _disposeCts.Dispose();
            }
        }

        private async Task RunInitializationAsync(TaskCompletionSource<FirebaseInitResult> tcs)
        {
            var stopwatch = Stopwatch.StartNew();
            var attempts = 0;
            FirebaseInitResult result = default;
            CancellationTokenSource? linkedCts = null;

            try
            {
                CancellationToken runToken = default;
                var alreadyDisposed = false;

                lock (_gate)
                {
                    if (_disposed)
                    {
                        alreadyDisposed = true;
                    }
                    else if (_timeout.HasValue)
                    {
                        linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
                        linkedCts.CancelAfter(_timeout.Value);
                        runToken = linkedCts.Token;
                    }
                    else
                    {
                        runToken = _disposeCts.Token;
                    }
                }

                if (alreadyDisposed)
                {
                    stopwatch.Stop();
                    result = FirebaseInitResult.Disabled("Firebase Core has been disposed.");
                }
                else
                {
                    try
                    {
                        result = await ExecuteInitializationSequenceAsync(
                                stopwatch,
                                incrementAttempt: () =>
                                {
                                    attempts++;
                                    lock (_gate)
                                    {
                                        _totalDependencyCheckAttempts++;
                                    }
                                },
                                runToken
                            )
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException exception) when (runToken.IsCancellationRequested)
                    {
                        stopwatch.Stop();
                        var disposed = IsDisposed;
                        var reason = disposed ? FirebaseInitFailureReason.Disabled : FirebaseInitFailureReason.TimedOut;
                        var message = disposed
                            ? "Firebase Core initialization was canceled because the service was disposed."
                            : $"Firebase Core initialization timed out after {stopwatch.Elapsed.TotalMilliseconds:F0}ms.";
                        result = FirebaseInitResult.Failed(
                            reason,
                            FirebaseDependencyStatus.Unknown,
                            attempts,
                            stopwatch.Elapsed,
                            message,
                            exception
                        );
                    }
                    catch (Exception exception)
                    {
                        stopwatch.Stop();
                        result = FirebaseInitResult.Failed(
                            FirebaseInitFailureReason.UnexpectedError,
                            FirebaseDependencyStatus.Unknown,
                            attempts,
                            stopwatch.Elapsed,
                            "Unexpected error while initializing Firebase.",
                            exception
                        );
                    }
                }

                FirebaseInitState newState = default;
                FirebaseCoreStats statsSnapshot = default;
                Action?[]? readyToInvoke = null;
                var suppressNotifications = false;

                lock (_gate)
                {
                    if (ReferenceEquals(_inFlight, tcs))
                    {
                        _inFlight = null;
                    }

                    if (_disposed)
                    {
                        suppressNotifications = true;
                        ClearReadyCallbacksLocked();
                        if (result.IsSuccess || result.FailureReason != FirebaseInitFailureReason.Disabled)
                        {
                            result = FirebaseInitResult.Disabled("Firebase Core has been disposed.");
                        }

                        _lastResult = result;
                        _state = FirebaseInitState.Failed;
                    }
                    else
                    {
                        _lastResult = result;
                        if (result.IsSuccess)
                        {
                            _state = FirebaseInitState.Ready;
                            if (_readyCallbacks.Count > 0)
                            {
                                readyToInvoke = new Action?[_readyCallbacks.Count];
                                for (var i = 0; i < _readyCallbacks.Count; i++)
                                {
                                    readyToInvoke[i] = _readyCallbacks[i].Callback;
                                }

                                ClearReadyCallbacksLocked();
                            }
                        }
                        else
                        {
                            _state = FirebaseInitState.Failed;
                            _totalFailures++;
                        }

                        newState = _state;
                        statsSnapshot = CreateStatsLocked();
                    }
                }

                if (!suppressNotifications)
                {
                    if (!result.IsSuccess)
                    {
                        InvokeSafely(_failureHandler, result);
                    }

                    RaiseEvent(StateChanged, newState);
                    if (result.IsSuccess)
                    {
                        RaiseEvent(Initialized, result);
                    }
                    else
                    {
                        RaiseEvent(InitializationFailed, result);
                    }

                    RaiseEvent(StatsChanged, statsSnapshot);

                    if (readyToInvoke is not null)
                    {
                        for (var i = 0; i < readyToInvoke.Length; i++)
                        {
                            InvokeSafely(readyToInvoke[i]);
                        }
                    }
                }
            }
            finally
            {
                linkedCts?.Dispose();

                var shouldDisposeCts = false;
                var shouldClearEvents = false;

                lock (_gate)
                {
                    if (ReferenceEquals(_inFlight, tcs))
                    {
                        _inFlight = null;
                    }

                    _activeRunCount--;
                    if (_disposed && _activeRunCount == 0)
                    {
                        if (!_disposeCtsDisposed)
                        {
                            _disposeCtsDisposed = true;
                            shouldDisposeCts = true;
                        }

                        shouldClearEvents = true;
                    }
                }

                if (shouldClearEvents)
                {
                    ClearEventHandlers();
                }

                if (shouldDisposeCts)
                {
                    _disposeCts.Dispose();
                }

                tcs.TrySetResult(result);
            }
        }

        private async Task<FirebaseInitResult> ExecuteInitializationSequenceAsync(
            Stopwatch stopwatch,
            Action incrementAttempt,
            CancellationToken cancellationToken
        )
        {
            var attempts = 0;
            FirebaseDependencyStatus dependencyStatus;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                attempts++;
                incrementAttempt();

                try
                {
                    dependencyStatus = await AwaitWithCancellationAsync(
                            _backend.CheckAndFixDependenciesAsync(cancellationToken),
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    break;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception) when (attempts < _maxRetryAttempts && _retryPredicate(exception))
                {
                    try
                    {
                        await AwaitWithCancellationAsync(
                                _delayProvider(_retryDelay, cancellationToken),
                                cancellationToken
                            )
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception delayException)
                    {
                        stopwatch.Stop();
                        return FirebaseInitResult.Failed(
                            FirebaseInitFailureReason.DependencyCheckFailed,
                            FirebaseDependencyStatus.Unknown,
                            attempts,
                            stopwatch.Elapsed,
                            "Failed while waiting to retry Firebase dependency check.",
                            delayException
                        );
                    }
                }
                catch (Exception exception)
                {
                    stopwatch.Stop();
                    return FirebaseInitResult.Failed(
                        FirebaseInitFailureReason.DependencyCheckFailed,
                        FirebaseDependencyStatus.Unknown,
                        attempts,
                        stopwatch.Elapsed,
                        "Failed to check Firebase dependencies.",
                        exception
                    );
                }
            }

            if (dependencyStatus != FirebaseDependencyStatus.Available)
            {
                stopwatch.Stop();
                return FirebaseInitResult.Failed(
                    FirebaseInitFailureReason.DependencyUnavailable,
                    dependencyStatus,
                    attempts,
                    stopwatch.Elapsed,
                    $"Could not resolve all Firebase dependencies: {dependencyStatus}"
                );
            }

            cancellationToken.ThrowIfCancellationRequested();

            bool appCreated;
            try
            {
                appCreated = await AwaitWithCancellationAsync(
                        _backend.EnsureAppCreatedAsync(cancellationToken),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                stopwatch.Stop();
                return FirebaseInitResult.Failed(
                    FirebaseInitFailureReason.AppCreationFailed,
                    dependencyStatus,
                    attempts,
                    stopwatch.Elapsed,
                    "Failed to create the Firebase app.",
                    exception
                );
            }

            stopwatch.Stop();
            if (!appCreated)
            {
                return FirebaseInitResult.Failed(
                    FirebaseInitFailureReason.AppCreationFailed,
                    dependencyStatus,
                    attempts,
                    stopwatch.Elapsed,
                    "Firebase app instance was not created."
                );
            }

            return FirebaseInitResult.Succeeded(attempts, stopwatch.Elapsed);
        }

        private FirebaseCoreStats CreateStatsLocked() =>
            new(_state, _totalRuns, _totalDependencyCheckAttempts, _dedupHits, _cacheHits, _totalFailures, _lastResult);

        private void ClearReadyCallbacksLocked()
        {
            for (var i = 0; i < _readyCallbacks.Count; i++)
            {
                _readyCallbacks[i].ClearCallback();
            }

            _readyCallbacks.Clear();
        }

        private void ClearEventHandlers()
        {
            StateChanged = null;
            Initialized = null;
            InitializationFailed = null;
            StatsChanged = null;
        }

        private void RemoveReadySubscription(ReadySubscription subscription)
        {
            lock (_gate)
            {
                _readyCallbacks.Remove(subscription);
            }
        }

        private static void RaiseEvent<T>(Action<T>? handler, T arg)
        {
            if (handler is null)
            {
                return;
            }

            foreach (var listener in handler.GetInvocationList())
            {
                InvokeSafely((Action<T>)listener, arg);
            }
        }

        private static void InvokeSafely(Action? callback)
        {
            if (callback is null)
            {
                return;
            }

            try
            {
                callback();
            }
            catch (Exception)
            {
                // フェイルセーフ: リスナーの例外で初期化基盤や他の購読者を壊さない
            }
        }

        private static void InvokeSafely<T>(Action<T>? callback, T arg)
        {
            if (callback is null)
            {
                return;
            }

            try
            {
                callback(arg);
            }
            catch (Exception)
            {
                // フェイルセーフ: リスナーの例外で初期化基盤や他の購読者を壊さない
            }
        }

        private static async ValueTask<bool> AwaitWaitUntilReadyAsync(ValueTask<FirebaseInitResult> resultTask)
        {
            var result = await resultTask.ConfigureAwait(false);
            return result.IsSuccess;
        }

        private static async Task<FirebaseInitResult> WaitWithCancellationAsync(
            Task<FirebaseInitResult> task,
            CancellationToken cancellationToken
        )
        {
            var cancelTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = cancellationToken.Register(
                static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
                cancelTcs
            );

            var completed = await Task.WhenAny(task, cancelTcs.Task).ConfigureAwait(false);
            if (!ReferenceEquals(completed, task))
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            return await task.ConfigureAwait(false);
        }

        private static async ValueTask<T> AwaitWithCancellationAsync<T>(
            ValueTask<T> valueTask,
            CancellationToken cancellationToken
        )
        {
            if (valueTask.IsCompleted || !cancellationToken.CanBeCanceled)
            {
                return await valueTask.ConfigureAwait(false);
            }

            var task = valueTask.AsTask();
            var cancelTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = cancellationToken.Register(
                static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
                cancelTcs
            );

            var completed = await Task.WhenAny(task, cancelTcs.Task).ConfigureAwait(false);
            if (!ReferenceEquals(completed, task))
            {
                ObserveException(task);
                cancellationToken.ThrowIfCancellationRequested();
            }

            return await task.ConfigureAwait(false);
        }

        private static async Task AwaitWithCancellationAsync(Task task, CancellationToken cancellationToken)
        {
            if (task.IsCompleted || !cancellationToken.CanBeCanceled)
            {
                await task.ConfigureAwait(false);
                return;
            }

            var cancelTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = cancellationToken.Register(
                static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
                cancelTcs
            );

            var completed = await Task.WhenAny(task, cancelTcs.Task).ConfigureAwait(false);
            if (!ReferenceEquals(completed, task))
            {
                ObserveException(task);
                cancellationToken.ThrowIfCancellationRequested();
            }

            await task.ConfigureAwait(false);
        }

        private static void ObserveException(Task task)
        {
            _ = task.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
        }

        private sealed class ReadySubscription : IDisposable
        {
            private FirebaseCoreService? _owner;
            private Action? _callback;

            public ReadySubscription(FirebaseCoreService owner, Action callback)
            {
                _owner = owner;
                _callback = callback;
            }

            public Action? Callback => Volatile.Read(ref _callback);

            public void ClearCallback() => Interlocked.Exchange(ref _callback, null);

            public void Dispose()
            {
                ClearCallback();
                var owner = Interlocked.Exchange(ref _owner, null);
                owner?.RemoveReadySubscription(this);
            }
        }

        private sealed class NoOpDisposable : IDisposable
        {
            public static readonly NoOpDisposable Instance = new();

            public void Dispose() { }
        }
    }
}
