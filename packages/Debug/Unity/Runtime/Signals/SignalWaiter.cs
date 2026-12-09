using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Debug.Signals
{
    internal sealed class SignalWaiter : IDisposable
    {
        private readonly object _gate = new();
        private readonly List<PendingWait> _waits = new();
        private readonly TimeProvider _timeProvider;
        private bool _disposed;

        public SignalWaiter(TimeProvider timeProvider)
        {
            _timeProvider = timeProvider;
        }

        public Task<bool> WaitForAsync(
            Func<SignalStateSnapshot> captureSnapshot,
            Func<SignalStateSnapshot, bool> predicate,
            TimeSpan timeout,
            CancellationToken cancellationToken
        )
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled<bool>(cancellationToken);
            }

            if (predicate(captureSnapshot()))
            {
                return Task.FromResult(true);
            }

            if (timeout == TimeSpan.Zero)
            {
                return Task.FromResult(false);
            }

            return RegisterWait(captureSnapshot, predicate, timeout, cancellationToken);
        }

        public void NotifyStateChanged(Func<SignalStateSnapshot> captureSnapshot)
        {
            PendingWait[] candidates;
            lock (_gate)
            {
                if (_waits.Count == 0 || _disposed)
                {
                    return;
                }

                candidates = _waits.ToArray();
            }

            // Evaluate predicates outside lock to prevent lock-inversion deadlocks.
            var snapshot = captureSnapshot();
            for (var i = 0; i < candidates.Length; i++)
            {
                var wait = candidates[i];
                if (wait.IsCompleted)
                {
                    continue;
                }

                try
                {
                    if (wait.Predicate(snapshot))
                    {
                        CompleteWait(wait, result: true);
                    }
                }
                catch (Exception ex)
                {
                    FailWait(wait, ex);
                }
            }
        }

        public void Dispose()
        {
            PendingWait[] pending;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                pending = _waits.ToArray();
                _waits.Clear();
            }

            for (var i = 0; i < pending.Length; i++)
            {
                pending[i].TrySetResult(false);
                pending[i].CleanupResources();
            }
        }

        private Task<bool> RegisterWait(
            Func<SignalStateSnapshot> captureSnapshot,
            Func<SignalStateSnapshot, bool> predicate,
            TimeSpan timeout,
            CancellationToken cancellationToken
        )
        {
            var wait = new PendingWait(predicate);
            lock (_gate)
            {
                if (_disposed)
                {
                    return Task.FromResult(false);
                }

                _waits.Add(wait);
            }

            // Re-check after registration to close the check-then-register race window.
            try
            {
                if (predicate(captureSnapshot()))
                {
                    CompleteWait(wait, result: true);
                    return wait.Task;
                }
            }
            catch (Exception ex)
            {
                FailWait(wait, ex);
                return wait.Task;
            }

            if (timeout != Timeout.InfiniteTimeSpan)
            {
                var timer = _timeProvider.CreateTimer(
                    static state =>
                    {
                        var (owner, target) = ((SignalWaiter, PendingWait))state!;
                        owner.CompleteWait(target, result: false);
                    },
                    (this, wait),
                    timeout,
                    Timeout.InfiniteTimeSpan
                );
                wait.AttachTimer(timer);
            }

            if (cancellationToken.CanBeCanceled)
            {
                var reg = cancellationToken.Register(
                    static state =>
                    {
                        var (owner, target, token) = ((SignalWaiter, PendingWait, CancellationToken))state!;
                        owner.CancelWait(target, token);
                    },
                    (this, wait, cancellationToken)
                );
                wait.AttachRegistration(reg);
            }

            return wait.Task;
        }

        private void CompleteWait(PendingWait wait, bool result)
        {
            RemoveWait(wait);
            wait.TrySetResult(result);
            wait.CleanupResources();
        }

        private void FailWait(PendingWait wait, Exception exception)
        {
            RemoveWait(wait);
            wait.TrySetException(exception);
            wait.CleanupResources();
        }

        private void CancelWait(PendingWait wait, CancellationToken token)
        {
            RemoveWait(wait);
            wait.TrySetCanceled(token);
            wait.CleanupResources();
        }

        private void RemoveWait(PendingWait wait)
        {
            lock (_gate)
            {
                _waits.Remove(wait);
            }
        }

        private sealed class PendingWait
        {
            private readonly TaskCompletionSource<bool> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private ITimer? _timer;
            private CancellationTokenRegistration _registration;
            private int _hasRegistration;
            private int _cleanedUp;

            public PendingWait(Func<SignalStateSnapshot, bool> predicate)
            {
                Predicate = predicate;
            }

            public Func<SignalStateSnapshot, bool> Predicate { get; }

            public Task<bool> Task => _tcs.Task;

            public bool IsCompleted => _tcs.Task.IsCompleted;

            public void AttachTimer(ITimer timer)
            {
                var existing = Interlocked.Exchange(ref _timer, timer);
                existing?.Dispose();
                if (Volatile.Read(ref _cleanedUp) != 0)
                {
                    var toDispose = Interlocked.Exchange(ref _timer, null);
                    toDispose?.Dispose();
                }
            }

            public void AttachRegistration(CancellationTokenRegistration registration)
            {
                _registration = registration;
                Interlocked.Exchange(ref _hasRegistration, 1);
                if (Volatile.Read(ref _cleanedUp) != 0 && Interlocked.Exchange(ref _hasRegistration, 0) == 1)
                {
                    _registration.Dispose();
                }
            }

            public void TrySetResult(bool result) => _tcs.TrySetResult(result);

            public void TrySetException(Exception exception) => _tcs.TrySetException(exception);

            public void TrySetCanceled(CancellationToken token) => _tcs.TrySetCanceled(token);

            public void CleanupResources()
            {
                if (Interlocked.Exchange(ref _cleanedUp, 1) != 0)
                {
                    return;
                }

                var timer = Interlocked.Exchange(ref _timer, null);
                timer?.Dispose();

                if (Interlocked.Exchange(ref _hasRegistration, 0) == 1)
                {
                    _registration.Dispose();
                }
            }
        }
    }
}
