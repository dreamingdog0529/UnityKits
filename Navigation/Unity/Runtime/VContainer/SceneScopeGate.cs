using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

[assembly: InternalsVisibleTo("UnityKits.Navigation.Tests.EditMode.VContainer")]

namespace UnityKits.Navigation.VContainer
{
    internal sealed partial class SceneScopeGate
    {
        public static SceneScopeGate Shared { get; } = new();

        private readonly object _sync = new();
        private readonly Queue<Waiter> _waiters = new();
        private bool _isHeld;
        private long _generation;

        [OnEnteringPlayMode]
        [OnExitingPlayMode]
        private static void ResetShared()
        {
            Shared.Reset();
        }

        internal void Reset()
        {
            List<Waiter>? stale = null;
            lock (_sync)
            {
                _generation++;
                _isHeld = false;
                if (_waiters.Count > 0)
                {
                    stale = new List<Waiter>(_waiters.Count);
                    while (_waiters.Count > 0)
                    {
                        stale.Add(_waiters.Dequeue());
                    }
                }
            }

            if (stale is not null)
            {
                for (var i = 0; i < stale.Count; i++)
                {
                    stale[i].Cancel(CancellationToken.None);
                }
            }
        }

        public ValueTask<long> WaitAsync(CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new ValueTask<long>(Task.FromCanceled<long>(cancellationToken));
            }

            Waiter waiter;
            lock (_sync)
            {
                if (!_isHeld)
                {
                    _isHeld = true;
                    return new ValueTask<long>(_generation);
                }

                waiter = new Waiter(cancellationToken);
                _waiters.Enqueue(waiter);
            }

            return new ValueTask<long>(waiter.Task);
        }

        public void Release(long generation)
        {
            Waiter? next = null;
            long currentGeneration;
            lock (_sync)
            {
                if (generation != _generation || !_isHeld)
                {
                    return;
                }

                currentGeneration = _generation;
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

            next?.Complete(currentGeneration);
        }

        private sealed class Waiter
        {
            private const int StatePending = 0;
            private const int StateClaimed = 1;
            private const int StateCanceled = 2;

            private readonly TaskCompletionSource<long> _source = new(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            private readonly CancellationToken _cancellationToken;
            private readonly CancellationTokenRegistration _registration;
            private int _state = StatePending;

            public Waiter(CancellationToken cancellationToken)
            {
                _cancellationToken = cancellationToken;
                if (cancellationToken.CanBeCanceled)
                {
                    _registration = cancellationToken.Register(
                        static state =>
                        {
                            var self = (Waiter)state!;
                            self.Cancel(self._cancellationToken);
                        },
                        this
                    );

                    if (Volatile.Read(ref _state) != StatePending)
                    {
                        _registration.Dispose();
                    }
                }
            }

            public Task<long> Task => _source.Task;

            public bool TryClaim()
            {
                if (Interlocked.CompareExchange(ref _state, StateClaimed, StatePending) != StatePending)
                {
                    return false;
                }

                _registration.Dispose();
                return true;
            }

            public void Complete(long generation) => _source.TrySetResult(generation);

            internal void Cancel(CancellationToken cancellationToken)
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
