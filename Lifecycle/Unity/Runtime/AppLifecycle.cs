using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Lifecycle
{
    public sealed class AppLifecycle : IAppLifecycle, IDisposable
    {
        private bool _isPaused;
        private bool _isFocused;
        private bool _isQuitting;
        private bool _disposed;
        private CancellationTokenSource? _quittingCts;
        private TaskCompletionSource<object?>? _quitTcs;

        public AppLifecycle(bool initialPaused = false, bool initialFocused = true)
        {
            _isPaused = initialPaused;
            _isFocused = initialFocused;
        }

        public bool IsPaused => _isPaused;

        public bool IsFocused => _isFocused;

        public bool IsQuitting => _isQuitting;

        public bool IsActive => !_isPaused && _isFocused && !_isQuitting;

        public CancellationToken QuittingToken
        {
            get
            {
                if (_isQuitting)
                {
                    return new CancellationToken(canceled: true);
                }

                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(AppLifecycle));
                }

                _quittingCts ??= new CancellationTokenSource();
                return _quittingCts.Token;
            }
        }

        public event Action<bool>? IsPausedChanged;

        public event Action<bool>? IsFocusedChanged;

        public event Action? LowMemory;

        public event Action? Quitting;

        public void SetPaused(bool isPaused)
        {
            if (_isPaused == isPaused)
            {
                return;
            }

            _isPaused = isPaused;
            IsPausedChanged?.Invoke(isPaused);
        }

        public void SetFocused(bool isFocused)
        {
            if (_isFocused == isFocused)
            {
                return;
            }

            _isFocused = isFocused;
            IsFocusedChanged?.Invoke(isFocused);
        }

        public void NotifyLowMemory()
        {
            if (_isQuitting)
            {
                return;
            }

            LowMemory?.Invoke();
        }

        public void NotifyQuitting()
        {
            if (_isQuitting)
            {
                return;
            }

            _isQuitting = true;

            if (!_disposed && _quittingCts is not null)
            {
                _quittingCts.Cancel();
            }

            _quitTcs?.TrySetResult(null);
            Quitting?.Invoke();
        }

        public Task WaitForQuitAsync(CancellationToken cancellationToken = default)
        {
            if (_isQuitting)
            {
                return Task.CompletedTask;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled(cancellationToken);
            }

            _quitTcs ??= new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!cancellationToken.CanBeCanceled)
            {
                return _quitTcs.Task;
            }

            return WaitForQuitWithCancellationAsync(_quitTcs.Task, cancellationToken);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _quittingCts?.Dispose();
            _quittingCts = null;
        }

        private static async Task WaitForQuitWithCancellationAsync(Task quitTask, CancellationToken cancellationToken)
        {
            var cancelTcs = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (
                cancellationToken.Register(
                    static state => ((TaskCompletionSource<object?>)state!).TrySetResult(null),
                    cancelTcs
                )
            )
            {
                var completed = await Task.WhenAny(quitTask, cancelTcs.Task).ConfigureAwait(false);
                if (completed != quitTask)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
            }
        }
    }
}
