using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Firebase.Crashlytics
{
    public sealed class CrashlyticsCoordinator
    {
        private readonly object _gate = new();
        private readonly ICrashlyticsBackend _backend;
        private readonly BufferedCrashReporter _reporter;
        private CrashlyticsInitializationState _state = CrashlyticsInitializationState.Uninitialized;
        private TaskCompletionSource<bool>? _inFlight;
        private int _attemptCount;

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

        public bool IsInitialized => State == CrashlyticsInitializationState.Succeeded;

        public int AttemptCount
        {
            get
            {
                lock (_gate)
                    return _attemptCount;
            }
        }

        public event Action<CrashlyticsInitializationState>? StateChanged;

        public ValueTask<bool> InitializeAsync(CancellationToken cancellationToken = default)
        {
            TaskCompletionSource<bool> inFlight;
            bool startNew = false;

            lock (_gate)
            {
                if (_state == CrashlyticsInitializationState.Succeeded)
                    return new ValueTask<bool>(true);

                if (cancellationToken.IsCancellationRequested)
                    return new ValueTask<bool>(Task.FromCanceled<bool>(cancellationToken));

                if (_inFlight is null)
                {
                    _inFlight = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _attemptCount++;
                    _state = CrashlyticsInitializationState.Initializing;
                    startNew = true;
                }

                inFlight = _inFlight;
            }

            if (startNew)
            {
                StateChanged?.Invoke(CrashlyticsInitializationState.Initializing);
                _ = RunInitializationAsync(inFlight);
            }

            return cancellationToken.CanBeCanceled
                ? WaitWithCancellationAsync(inFlight.Task, cancellationToken)
                : new ValueTask<bool>(inFlight.Task);
        }

        public void StartInBackground(CancellationToken cancellationToken = default)
        {
            _ = RunInBackgroundAsync(cancellationToken);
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

        private async Task RunInitializationAsync(TaskCompletionSource<bool> tcs)
        {
            ICrashReporter? target = null;
            try
            {
                target = await _backend.InitializeAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                target = null;
            }

            if (target is not null)
            {
                try
                {
                    _reporter.Activate(target);
                }
                catch (Exception)
                {
                    target = null;
                }
            }

            CrashlyticsInitializationState nextState;
            bool succeeded = target is not null;
            if (!succeeded)
                _reporter.DiscardToNoOp();

            lock (_gate)
            {
                nextState = succeeded
                    ? CrashlyticsInitializationState.Succeeded
                    : CrashlyticsInitializationState.Failed;
                _state = nextState;

                if (ReferenceEquals(_inFlight, tcs))
                    _inFlight = null;
            }

            StateChanged?.Invoke(nextState);
            tcs.TrySetResult(succeeded);
        }

        private static async ValueTask<bool> WaitWithCancellationAsync(
            Task<bool> task,
            CancellationToken cancellationToken
        )
        {
            var cancellationTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (
                cancellationToken.Register(
                    static state => ((TaskCompletionSource<bool>)state!).TrySetCanceled(),
                    cancellationTcs
                )
            )
            {
                var completed = await Task.WhenAny(task, cancellationTcs.Task).ConfigureAwait(false);
                return await completed.ConfigureAwait(false);
            }
        }
    }
}
