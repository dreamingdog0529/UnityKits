using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Firebase.Crashlytics
{
    public sealed class CrashlyticsCoordinator : IDisposable
    {
        private readonly object _gate = new();
        private readonly ICrashlyticsBackend _backend;
        private readonly BufferedCrashReporter _reporter;
        private readonly CancellationTokenSource _disposeCts = new();
        private CrashlyticsInitializationState _state = CrashlyticsInitializationState.Uninitialized;
        private TaskCompletionSource<bool>? _inFlight;
        private Exception? _lastError;
        private int _attemptCount;
        private int _activeRunCount;
        private bool _disposed;
        private bool _disposeCtsDisposed;

        public CrashlyticsCoordinator(ICrashlyticsBackend backend, BufferedCrashReporter? reporter = null)
        {
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
            _reporter = reporter ?? new BufferedCrashReporter();
        }

        public ICrashReporter Reporter => _reporter;

        public BufferedCrashReporter BufferedReporter => _reporter;

        public CrashlyticsInitializationState State
        {
            get
            {
                lock (_gate)
                    return _state;
            }
        }

        public bool IsInitialized
        {
            get
            {
                lock (_gate)
                    return !_disposed && _state == CrashlyticsInitializationState.Succeeded;
            }
        }

        public int AttemptCount
        {
            get
            {
                lock (_gate)
                    return _attemptCount;
            }
        }

        public Exception? LastError
        {
            get
            {
                lock (_gate)
                    return _lastError;
            }
        }

        public event Action<CrashlyticsInitializationState>? StateChanged;

        public ValueTask<bool> InitializeAsync(CancellationToken cancellationToken = default)
        {
            TaskCompletionSource<bool> inFlight;
            bool startNew = false;
            CancellationToken disposeToken = default;

            lock (_gate)
            {
                if (_disposed)
                    return new ValueTask<bool>(false);

                if (_state == CrashlyticsInitializationState.Succeeded)
                    return new ValueTask<bool>(true);

                if (cancellationToken.IsCancellationRequested)
                    return new ValueTask<bool>(Task.FromCanceled<bool>(cancellationToken));

                if (_inFlight is null)
                {
                    _inFlight = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _attemptCount++;
                    _activeRunCount++;
                    _lastError = null;
                    _state = CrashlyticsInitializationState.Initializing;
                    disposeToken = _disposeCts.Token;
                    startNew = true;
                }

                inFlight = _inFlight;
            }

            if (startNew)
            {
                RaiseStateChanged(CrashlyticsInitializationState.Initializing);
                _ = RunInitializationAsync(inFlight, disposeToken);
            }

            return cancellationToken.CanBeCanceled
                ? WaitWithCancellationAsync(inFlight.Task, cancellationToken)
                : new ValueTask<bool>(inFlight.Task);
        }

        public void StartInBackground(CancellationToken cancellationToken = default)
        {
            _ = RunInBackgroundAsync(cancellationToken);
        }

        public void Dispose()
        {
            bool disposeCtsNow = false;
            lock (_gate)
            {
                if (_disposed)
                    return;

                _disposed = true;
                if (_activeRunCount == 0 && !_disposeCtsDisposed)
                {
                    _disposeCtsDisposed = true;
                    disposeCtsNow = true;
                }
            }

            try
            {
                _disposeCts.Cancel();
            }
            catch (ObjectDisposedException) { }

            if (disposeCtsNow)
                _disposeCts.Dispose();

            StateChanged = null;
        }

        private async Task RunInBackgroundAsync(CancellationToken cancellationToken)
        {
            try
            {
                await InitializeAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception) { }
        }

        private async Task RunInitializationAsync(TaskCompletionSource<bool> tcs, CancellationToken disposeToken)
        {
            ICrashReporter? target = null;
            Exception? error = null;
            bool succeeded = false;

            try
            {
                try
                {
                    target = await _backend.InitializeAsync(disposeToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    error = ex;
                    target = null;
                }

                bool disposedBeforeActivate;
                lock (_gate)
                    disposedBeforeActivate = _disposed;

                if (target is not null && !disposedBeforeActivate)
                {
                    try
                    {
                        _reporter.Activate(target);
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                        target = null;
                    }
                }
                else
                {
                    target = null;
                }

                succeeded = target is not null;
                if (!succeeded)
                    _reporter.DiscardToNoOp();

                CrashlyticsInitializationState nextState = CrashlyticsInitializationState.Failed;
                bool shouldNotify = false;
                lock (_gate)
                {
                    if (ReferenceEquals(_inFlight, tcs))
                        _inFlight = null;

                    if (_disposed)
                    {
                        succeeded = false;
                        _state = CrashlyticsInitializationState.Failed;
                    }
                    else
                    {
                        _lastError = succeeded ? null : error;
                        nextState = succeeded
                            ? CrashlyticsInitializationState.Succeeded
                            : CrashlyticsInitializationState.Failed;
                        _state = nextState;
                        shouldNotify = true;
                    }
                }

                if (shouldNotify)
                    RaiseStateChanged(nextState);
            }
            finally
            {
                bool disposeCtsNow = false;
                lock (_gate)
                {
                    if (ReferenceEquals(_inFlight, tcs))
                        _inFlight = null;

                    _activeRunCount--;
                    if (_disposed && _activeRunCount == 0 && !_disposeCtsDisposed)
                    {
                        _disposeCtsDisposed = true;
                        disposeCtsNow = true;
                    }
                }

                tcs.TrySetResult(succeeded);

                if (disposeCtsNow)
                    _disposeCts.Dispose();
            }
        }

        private void RaiseStateChanged(CrashlyticsInitializationState state)
        {
            var handler = StateChanged;
            if (handler is null)
                return;

            var delegates = handler.GetInvocationList();
            for (var i = 0; i < delegates.Length; i++)
            {
                try
                {
                    ((Action<CrashlyticsInitializationState>)delegates[i])(state);
                }
                catch (Exception) { }
            }
        }

        private static async ValueTask<bool> WaitWithCancellationAsync(
            Task<bool> task,
            CancellationToken cancellationToken
        )
        {
            var cancellationTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (
                cancellationToken.Register(
                    static state =>
                    {
                        var pair = ((TaskCompletionSource<bool> Tcs, CancellationToken Token))state!;
                        pair.Tcs.TrySetCanceled(pair.Token);
                    },
                    (cancellationTcs, cancellationToken)
                )
            )
            {
                var completed = await Task.WhenAny(task, cancellationTcs.Task).ConfigureAwait(false);
                return await completed.ConfigureAwait(false);
            }
        }
    }
}
