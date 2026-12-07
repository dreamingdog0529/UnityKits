using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Navigation.VContainer
{
    internal sealed class SceneScopeGate
    {
        public static SceneScopeGate Shared { get; } = new();

        private readonly object _sync = new();
        private readonly Queue<Waiter> _waiters = new();
        private bool _isHeld;

        public ValueTask WaitAsync(CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new ValueTask(Task.FromCanceled(cancellationToken));
            }

            Waiter waiter;
            lock (_sync)
            {
                if (!_isHeld)
                {
                    _isHeld = true;
                    return default;
                }

                waiter = new Waiter(cancellationToken);
                _waiters.Enqueue(waiter);
            }

            return new ValueTask(waiter.Task);
        }

        public void Release()
        {
            Waiter? next = null;
            lock (_sync)
            {
                while (_waiters.Count > 0)
                {
                    var candidate = _waiters.Dequeue();
                    if (candidate.TryClaim())
                    {
                        next = candidate;
                        break;
                    }
                }

                if (next is null)
                {
                    _isHeld = false;
                }
            }

            next?.Complete();
        }

        private sealed class Waiter
        {
            private const int StatePending = 0;
            private const int StateClaimed = 1;
            private const int StateCanceled = 2;

            private readonly TaskCompletionSource<bool> _source = new(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            private readonly CancellationTokenRegistration _registration;
            private int _state = StatePending;

            public Waiter(CancellationToken cancellationToken)
            {
                if (cancellationToken.CanBeCanceled)
                {
                    _registration = cancellationToken.Register(
                        static state =>
                        {
                            var (self, token) = ((Waiter, CancellationToken))state!;
                            self.Cancel(token);
                        },
                        (this, cancellationToken)
                    );
                }
            }

            public Task Task => _source.Task;

            public bool TryClaim()
            {
                if (Interlocked.CompareExchange(ref _state, StateClaimed, StatePending) != StatePending)
                {
                    return false;
                }

                _registration.Dispose();
                return true;
            }

            public void Complete() => _source.TrySetResult(true);

            private void Cancel(CancellationToken cancellationToken)
            {
                if (Interlocked.CompareExchange(ref _state, StateCanceled, StatePending) != StatePending)
                {
                    return;
                }

                _registration.Dispose();
                _source.TrySetCanceled(cancellationToken);
            }
        }
    }
}
